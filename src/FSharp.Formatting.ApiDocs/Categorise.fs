/// Internal helpers for grouping API doc entities and members by their declared categories
[<RequireQualifiedAccess>]
module internal FSharp.Formatting.ApiDocs.Categorise

open System
open System.Collections.Generic

/// Returns entities/members sorted by CategoryIndex then category name, with excluded items removed
let private getSortedCategories xs exclude category categoryIndex =
    xs
    |> List.filter (exclude >> not)
    |> List.groupBy (category)
    |> List.map (fun (cat, xs) -> (cat, xs, xs |> List.minBy (categoryIndex)))
    |> List.sortBy (fun (cat, _xs, x) -> categoryIndex x, cat)
    |> List.map (fun (cat, xs, _x) -> cat, xs)

/// Groups members by their Category/CategoryIndex, keeping every overload group intact in a
/// single category (the earliest category declared by any overload in the group) so entity pages,
/// overload pages, and the search index always agree on grouping and anchors.
let getMembersByCategory (members: ApiDocMember list) =
    let visible = members |> List.filter (fun m -> not m.Exclude)
    let groups = ApiDocMemberGroup.Group visible

    let groupCategory (g: ApiDocMemberGroup) =
        let chosen = g.Members |> List.minBy (fun m -> m.CategoryIndex, m.Category)
        chosen.Category, chosen.CategoryIndex

    groups
    |> List.groupBy (fun g -> fst (groupCategory g))
    |> List.map (fun (cat, gs) ->
        let minIdx = gs |> List.map (fun g -> snd (groupCategory g)) |> List.min
        (cat, gs, minIdx))
    |> List.sortBy (fun (cat, _gs, minIdx) -> minIdx, cat)
    |> List.mapi (fun i (key, gs, _minIdx) ->
        let elems = gs |> List.sortBy (fun g -> g.Name) |> List.collect (fun g -> g.Members)

        let name =
            if String.IsNullOrEmpty(key) then
                "Other module members"
            else
                key

        (i, elems, name))

/// Returns the categorised, sorted, and (optionally) suppressed entity list for a namespace
let entities (nsIndex: int, ns: ApiDocNamespace, suppress) =
    let entities = ns.Entities

    let categories =
        getSortedCategories
            entities
            (fun (m: ApiDocEntity) -> m.Exclude)
            (fun (m: ApiDocEntity) -> m.Category)
            (fun (m: ApiDocEntity) -> m.CategoryIndex)

    let allByCategory =
        [
            for (catIndex, (categoryName, (categoryEntities: ApiDocEntity list))) in Seq.indexed categories do
                let categoryName =
                    (if String.IsNullOrEmpty(categoryName) then
                         "Other namespace members"
                     else
                         categoryName)

                let index = String.Format("{0}_{1}", nsIndex, catIndex)

                let categoryEntities =
                    // When calculating list-of-namespaces suppress some entries
                    // Some bespoke hacks to make FSharp.Core docs look ok.
                    //
                    // TODO: use <exclude /> to do these, or work out if there's a better way
                    if suppress then
                        categoryEntities
                        |> List.filter (fun e ->
                            // Remove FSharp.Data.UnitSystems.SI from the list-of-namespaces
                            // display - it's just so rarely used, has long names and dominates the docs.
                            //
                            // See https://github.com/fsharp/fsharp-core-docs/issues/57, we may rethink this
                            (e.Symbol.Namespace <> Some "Microsoft.FSharp.Data.UnitSystems.SI.UnitSymbols")
                            && (e.Symbol.Namespace <> Some "Microsoft.FSharp.Data.UnitSystems.SI.UnitNames")

                            &&

                            // Don't show 'AnonymousObject' in list-of-namespaces navigation
                            not (
                                e.Symbol.Namespace = Some "Microsoft.FSharp.Linq.RuntimeHelpers"
                                && e.Symbol.DisplayName = "AnonymousObject"
                            )

                            &&

                            // Don't show 'FSharp.Linq.QueryRunExtensions' in list-of-namespaces navigation
                            not (
                                e.Symbol.Namespace = Some "Microsoft.FSharp.Linq.QueryRunExtensions"
                                && e.Symbol.DisplayName = "LowPriority"
                            )

                            &&

                            not (
                                e.Symbol.Namespace = Some "Microsoft.FSharp.Linq.QueryRunExtensions"
                                && e.Symbol.DisplayName = "HighPriority"
                            ))
                    else
                        categoryEntities

                // We currently suppress all obsolete entries all the time
                let categoryEntities = categoryEntities |> List.filter (fun e -> not e.IsObsolete)

                let categoryEntities =
                    categoryEntities
                    |> List.sortBy (fun e ->
                        (e.Symbol.DisplayName.ToLowerInvariant(),
                         e.Symbol.GenericParameters.Count,
                         e.Name,
                         (if e.IsTypeDefinition then e.UrlBaseName else "ZZZ")))

                if categoryEntities.Length > 0 then
                    yield
                        {|
                            CategoryName = categoryName
                            CategoryIndex = index
                            CategoryEntites = categoryEntities
                        |}
        ]

    allByCategory

/// Returns the overload groups (more than one member) of an entity, with excluded and obsolete
/// members removed, matching what the entity page shows.
let overloadGroupsForEntity (entity: ApiDocEntity) =
    entity.MemberGroups |> List.filter (fun g -> g.IsOverloadGroup)

/// The key identifying an overload group of an entity in the overload-page name map.
let overloadGroupKey (entityUrlBaseName: string) (group: ApiDocMemberGroup) =
    sprintf "%s|%A|%s|%s" entityUrlBaseName group.Kind group.ExtendedTypeKey group.Name

/// Returns every entity of the model that has a page. An excluded entity has none, but the entities
/// nested in it do.
let entitiesWithPage (model: ApiDocModel) =
    let rec collect (e: ApiDocEntity) =
        [
            if not e.Exclude then
                yield e
            yield! e.NestedEntities |> List.collect collect
        ]

    [
        for ns in model.Collection.Namespaces do
            for e in ns.Entities do
                yield! collect e
    ]

/// Maps every overload group in the model to the URL base name of the page generated for it.
/// The default name (<see cref="P:ApiDocMemberGroup.DefaultUrlBaseName"/>) is used unless it
/// collides with the index page, a namespace page, an entity page, or another overload page,
/// in which case a numeric suffix is appended. All renderers and the search index resolve
/// overload-page URLs through this map so they agree on the name.
let overloadPageBaseNames (model: ApiDocModel) =
    let entities = entitiesWithPage model

    let reserved = HashSet<string>(StringComparer.OrdinalIgnoreCase)
    reserved.Add("index") |> ignore

    for ns in model.Collection.Namespaces do
        reserved.Add(ns.UrlBaseName) |> ignore

    for e in entities do
        reserved.Add(e.UrlBaseName) |> ignore

    let result = Dictionary<string, string>()

    for e in entities do
        for group in overloadGroupsForEntity e do
            let baseName = group.DefaultUrlBaseName(e.UrlBaseName)

            let mutable resolved = baseName
            let mutable suffix = 2

            while reserved.Contains(resolved) do
                resolved <- sprintf "%s-%d" baseName suffix
                suffix <- suffix + 1

            reserved.Add(resolved) |> ignore
            result.[overloadGroupKey e.UrlBaseName group] <- resolved

    result

/// Tries to resolve the URL base name of the page generated for an overload group.
/// Returns None when no overload page was generated for that declaring entity in the model
/// (e.g. inherited members from an external base type), so callers avoid emitting 404 links.
let tryResolveOverloadBaseName
    (pageBaseNames: IDictionary<string, string>)
    (entityUrlBaseName: string)
    (group: ApiDocMemberGroup)
    =
    match pageBaseNames.TryGetValue(overloadGroupKey entityUrlBaseName group) with
    | true, baseName -> Some baseName
    | false, _ -> None

/// Resolves the URL of the generated overload page for a group, or None if no page exists for it.
let tryOverloadPageUrl
    (pageBaseNames: IDictionary<string, string>)
    root
    collectionName
    qualify
    extensionInUrl
    (group: ApiDocMemberGroup)
    =
    match group.Members with
    | head :: _ ->
        tryResolveOverloadBaseName pageBaseNames head.UrlBaseName group
        |> Option.map (fun baseName ->
            ApiDocMemberGroup.GetUrl(baseName, root, collectionName, qualify, extensionInUrl))
    | [] -> None

/// The full name of a member for a reader, calling a constructor what it is.
let memberTitle (entityName: string) (memberName: string) =
    if memberName.Trim('`') = ".ctor" then
        sprintf "%s Constructor" entityName
    else
        sprintf "%s.%s" entityName memberName

/// Builds the heading/title for an overload group page (shared by HTML and Markdown renderers).
let overloadGroupTitle (entityName: string) (group: ApiDocMemberGroup) = memberTitle entityName group.Name

/// Returns the category groups for every namespace in the model, skipping empty namespaces
let model (apiDocModel: ApiDocModel) =
    [
        for (nsIndex, ns) in Seq.indexed apiDocModel.Collection.Namespaces do
            let allByCategory = entities (nsIndex, ns, true)

            if allByCategory.Length > 0 then
                allByCategory, ns
    ]
