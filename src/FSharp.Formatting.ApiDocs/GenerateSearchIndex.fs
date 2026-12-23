/// Internal module for building the JSON search index from an <see cref="ApiDocModel"/>
module internal FSharp.Formatting.ApiDocs.GenerateSearchIndex

open FSharp.Formatting.ApiDocs

/// The members that the page of an entity shows
let visibleMembers (e: ApiDocEntity) =
    e.MemberGroups |> List.collect (fun group -> group.Members)

/// The search index type tag used to identify API-docs entries
[<Literal>]
let ApiDocs = "apiDocs"

/// Builds all search index entries for the given <see cref="ApiDocModel"/>, with the URIs
/// built for the given root ("" gives URIs relative to the root of the site).
let searchIndexEntriesForModelWithRoot (root: string) (model: ApiDocModel) =
    let overloadPageBaseNames = Categorise.overloadPageBaseNames model

    /// Builds a single search entry for a member under the given enclosing entity name.
    /// Overloaded members link to their anchor on the generated overload-group page;
    /// other members link to their anchor on the entity page, as before.
    let doMember enclName (uri: string) (memb: ApiDocMember) =
        let title = Categorise.memberTitle enclName memb.Name

        let cnt =
            [
                yield title
                yield memb.Name
                yield memb.Comment.Summary.HtmlText
                match memb.Comment.Remarks with
                | None -> ()
                | Some s -> yield s.HtmlText
            ]
            |> String.concat " \n"

        {
            uri = uri
            title = title
            content = cnt
            ``type`` = ApiDocs
            headings = List.empty
        }

    /// Maps each overloaded member to its URL on the overload-group page generated for its group
    let overloadMemberUris (entity: ApiDocEntity) =
        let uris = System.Collections.Generic.Dictionary<ApiDocMember, string>()

        for group in Categorise.overloadGroupsForEntity entity do
            match Categorise.tryResolveOverloadBaseName overloadPageBaseNames entity.UrlBaseName group with
            | Some baseName ->
                let pageUrl =
                    ApiDocMemberGroup.GetUrl(
                        baseName,
                        root,
                        model.Collection.CollectionName,
                        model.Qualify,
                        model.FileExtensions.InUrl
                    )

                for (index, memb) in List.indexed group.Members do
                    uris.[memb] <- pageUrl + "#" + group.AnchorForIndex(index)
            | None -> ()

        uris

    let refs =
        [|
            for nsp in model.Collection.Namespaces do
                // Namespace entry: content lists all child type/module names for search
                let ctn =
                    [
                        for e in nsp.Entities do
                            if not e.Exclude then
                                e.Name
                    ]
                    |> String.concat " \n"

                {
                    uri = nsp.Url(root, model.Collection.CollectionName, model.Qualify, model.FileExtensions.InUrl)
                    title = nsp.Name
                    content = ctn
                    ``type`` = ApiDocs
                    headings = List.empty
                }

            // One entry per entity (type/module), plus one per member
            for e in Categorise.entitiesWithPage model do
                let cnt =
                    [
                        e.Name
                        e.Comment.Summary.HtmlText
                        match e.Comment.Remarks with
                        | None -> ()
                        | Some s -> s.HtmlText
                        for ne in e.NestedEntities do
                            e.Name + "." + ne.Name
                            ne.Name

                        for memb in visibleMembers e do
                            Categorise.memberTitle e.Name memb.Name
                            memb.Name

                    ]
                    |> String.concat " \n"


                let url = e.Url(root, model.Collection.CollectionName, model.Qualify, model.FileExtensions.InUrl)

                {
                    uri = url
                    title = e.Name
                    content = cnt
                    ``type`` = ApiDocs
                    headings = List.empty
                }

                let overloadUris = overloadMemberUris e

                for memb in visibleMembers e do
                    let uri =
                        match overloadUris.TryGetValue(memb) with
                        | true, overloadUri -> overloadUri
                        | false, _ ->
                            memb.Url(root, model.Collection.CollectionName, model.Qualify, model.FileExtensions.InUrl)

                    doMember e.Name uri memb

        |]

    refs

/// Builds all search index entries for the given <see cref="ApiDocModel"/>
let searchIndexEntriesForModel (model: ApiDocModel) =
    searchIndexEntriesForModelWithRoot model.Root model
