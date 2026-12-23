[<NUnit.Framework.TestFixture>]
module ApiDocs.Tests

open System
open System.Text.RegularExpressions
open FsUnit
open System.IO
open NUnit.Framework
open FSharp.Formatting.ApiDocs
open FSharp.Formatting.Templating
open FsUnitTyped

/// Tool tips are now marked up with the same token classes as the snippet they
/// describe, so strip the tags before asserting on what a tip actually says.
let private withoutTags (html: string) =
    System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", "")

// --------------------------------------------------------------------------------------
// Run the metadata formatter on sample project
// --------------------------------------------------------------------------------------

type OutputFormat =
    | Html
    | Markdown

    member x.Extension =
        match x with
        | Html -> "html"
        | Markdown -> "md"

    member x.ExtensionInUrl =
        match x with
        | Html -> ".html"
        | Markdown -> ""

type DocsGenerator(format: OutputFormat) =
    member _.Run(input, output, collectionName, template, substitutions, ?libDirs, ?root) =
        let root = defaultArg root "/"
        let libDirs = defaultArg libDirs []

        match format with
        | Html ->
            ApiDocs.GenerateHtml(
                input,
                output,
                collectionName = collectionName,
                template = template,
                substitutions = substitutions,
                libDirs = libDirs,
                root = root
            )
        | Markdown ->
            ApiDocs.GenerateMarkdown(
                input,
                output,
                collectionName = collectionName,
                template = template,
                substitutions = substitutions,
                libDirs = libDirs,
                root = root
            )

let formats = [ Html; Markdown ]

let (</>) a b = Path.Combine(a, b)
let fullpath = Path.GetFullPath
let fullpaths = List.map fullpath

let root = __SOURCE_DIRECTORY__ |> fullpath


// NOTE - For these tests to run properly they require the output of all the metadata
// test project to be directed to the directory below
let testBin = AttributeTests.testBin

let getOutputDir (format: OutputFormat) (uniq: string) =
    let outDir = __SOURCE_DIRECTORY__ + "/output/" + format.Extension + "/" + uniq

    while (try
               Directory.Exists outDir
           with _ ->
               false) do
        Directory.Delete(outDir, true)

    Directory.CreateDirectory(outDir).FullName

let removeWhiteSpace (str: string) =
    str.Replace("\n", "").Replace("\r", "").Replace(" ", "")

let docTemplate (format: OutputFormat) =
    root </> (sprintf "../../docs/_template.%s" format.Extension)

let substitutions =
    [
        ParamKeys.``fsdocs-collection-name``, "F# TestProject"
        ParamKeys.``fsdocs-authors``, "Your Name"
        ParamKeys.``fsdocs-repository-link``, "http://github.com/fsprojects/fsharp-test-project"
        ParamKeys.root, "/root/"
        ParamKeys.``fsdocs-favicon-src``, "img/favicon.ico"
    ]

let generateApiDocs (libraries: string list) (format: OutputFormat) useMdComments uniq =
    try
        let output = getOutputDir format uniq

        let inputs = [ for x in libraries -> ApiDocInput.FromFile(x, mdcomments = useMdComments) ]

        let _metadata =
            DocsGenerator(format)
                .Run(
                    inputs,
                    output = output,
                    collectionName = "Collection",
                    template = docTemplate format,
                    substitutions = substitutions,
                    libDirs = [ root ]
                )

        let fileNames = Directory.GetFiles(output </> "reference")

        let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

        files

    with e ->
        printfn "Failed to Generate API Docs -\n%s\n\n%s\n" e.Message e.StackTrace

        System.AppDomain.CurrentDomain.GetAssemblies()
        |> Seq.iter (fun x ->
            try
                sprintf "%s\n - %s" x.FullName x.Location |> System.Console.WriteLine
            with e ->
                sprintf "\nError On - %A\n -- %s\n" x e.Message |> System.Console.WriteLine)

        reraise ()

do FSharp.Formatting.TestHelpers.enableLogging ()

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs seealso can find members`` (format: OutputFormat) =
    let library = testBin </> "TestLib3.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "TestLib3"

    let (textA, textB) =
        if format = OutputFormat.Html then
            "seealso.html#disposeOnUnmount", "seealso.html#unsubscribeOnUnmount"
        else
            "seealso#disposeOnUnmount", "seealso#unsubscribeOnUnmount"

    files.[(sprintf "test-seealso.%s" format.Extension)] |> shouldContainText textA

    files.[(sprintf "test-seealso.%s" format.Extension)] |> shouldContainText textB

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs links postfix FSharp.Core type constructors like list`` (format: OutputFormat) =
    // Regression test for #1316 / #1320: postfix type abbreviations such as `list` (which the
    // compiler surfaces as the abbreviation entity `FSharp.Collections.list<'T>`, not
    // `FSharpList<'T>`) should be linked using the abbreviation's own name, since
    // fsharp-core-docs publishes pages keyed by that name (e.g. "fsharp-collections-list-1"),
    // not by the abbreviated `FSharpList<'T>` definition (whose page would 404).
    let library = testBin </> "TestLib3.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "TestLib3-list-link"

    files.[(sprintf "test-seealso.%s" format.Extension)]
    |> shouldContainText "https://fsharp.github.io/fsharp-core-docs/reference/fsharp-collections-list-1"

let private countOccurrences (needle: string) (text: string) =
    let mutable count = 0
    let mutable index = text.IndexOf(needle, StringComparison.Ordinal)

    while index >= 0 do
        count <- count + 1
        index <- text.IndexOf(needle, index + needle.Length, StringComparison.Ordinal)

    count

[<Test>]
let ``ApiDocs groups overloaded members in the model`` () =
    // Issue #585: overloaded methods/constructors should be grouped together.
    let library = testBin </> "TestLib3.dll" |> fullpath
    let inputs = [ ApiDocInput.FromFile(library) ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "Collection", substitutions = substitutions, libDirs = [ root ])

    let entity =
        model.Collection.Namespaces
        |> List.collect (fun ns -> ns.Entities)
        |> List.find (fun e -> e.Name = "OverloadedCalculator")

    let overloads = entity.MemberGroups |> List.filter (fun g -> g.IsOverloadGroup)

    // Constructor display names arrive backtick-quoted from FCS ("``.ctor``").
    overloads
    |> List.map (fun g -> g.Name.Trim('`'))
    |> shouldEqual [ ".ctor"; "Add"; "Compute"; "Create"; "(+)" ]

    overloads |> List.forall (fun g -> g.Members.Length = 2) |> shouldEqual true

    // Obsolete members are excluded from MemberGroups so the model agrees with rendered pages.
    entity.MemberGroups
    |> List.exists (fun g -> g.Name = "ObsoletePair")
    |> shouldEqual false

    let single = entity.MemberGroups |> List.find (fun g -> g.Name = "Single")
    single.IsOverloadGroup |> shouldEqual false
    single.Members.Length |> shouldEqual 1

    // Type extensions on different extended types (String vs Int32) with the same name must not merge.
    let extModule =
        model.Collection.Namespaces
        |> List.collect (fun ns -> ns.Entities)
        |> List.find (fun e -> e.Name = "OverloadExtensions")

    let fooGroups = extModule.MemberGroups |> List.filter (fun g -> g.Name = "Foo")
    fooGroups.Length |> shouldEqual 2
    fooGroups |> List.forall (fun g -> not g.IsOverloadGroup) |> shouldEqual true

let private renderedUsageText (text: string) =
    System.Text.RegularExpressions.Regex.Replace(text.Replace("&#32;", " "), "<[^>]+>", "")

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs renders instance member parameter lists in usage text`` (format: OutputFormat) =
    let libraries = [ testBin </> "FsLib1.dll"; testBin </> "FsLib2.dll" ]
    let files = generateApiDocs libraries format false "InstanceMemberArgs"
    let page = renderedUsageText files.[sprintf "fslib-test_issue472_t.%s" format.Extension]
    page |> shouldContainText "this.MultArg(arg1, arg2)"
    page |> shouldContainText "this.MultArgTupled(arg)"
    page |> shouldContainText "this.MultPartial(arg1) (arg2)"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs numbers unnamed parameters in usage text like in the parameter list`` (format: OutputFormat) =
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] format false "TestLib3-unnamed-args"
    let page = renderedUsageText files.[sprintf "fslib-iunnamedparameters.%s" format.Extension]
    page |> shouldContainText "this.Tupled(arg0, arg1, arg2)"
    page |> shouldContainText "this.Curried(arg0, arg1) (arg2)"

    // The parameter list uses the same names, so the two cannot drift apart again
    let parameters = (removeWhiteSpace page).Replace("**", "")
    parameters |> shouldContainText "arg0:int"
    parameters |> shouldContainText "arg1:string"
    parameters |> shouldContainText "arg2:bool"
    // The last group of Curried must not restart the numbering
    parameters |> shouldNotContainText "arg0:bool"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs keeps each parameter in usage text as one unit and marks long parameter lists`` (format: OutputFormat) =
    // https://github.com/fsprojects/FSharp.Formatting/issues/1391
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] format false "TestLib3-usage-parameters"
    let page = files.[sprintf "fslib-usageparameters.%s" format.Extension]

    // the "?" stays in the same span as the name, so the line cannot break between them
    page |> shouldContainText "<span class=\"fsdocs-usage-param\">?count</span>"

    // a short list is not marked wide, a long one is, and each parameter carries its comma
    page
    |> shouldNotContainText "<span class=\"fsdocs-usage-params-wide\"><span class=\"fsdocs-usage-param\">?count"

    page
    |> shouldContainText
        "<span class=\"fsdocs-usage-params-wide\"><span class=\"fsdocs-usage-param\">?aVeryLongParameterName1,</span>"

    // the text itself is unchanged
    renderedUsageText page
    |> shouldContainText
        "this.Long(?aVeryLongParameterName1, ?aVeryLongParameterName2, ?aVeryLongParameterName3, ?aVeryLongParameterName4)"

[<Test>]
let ``ApiDocs tool tip does not repeat the usage text and is never empty`` () =
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] OutputFormat.Html false "TestLib3-tooltips"
    let pages = files.Values |> String.concat "" |> removeWhiteSpace

    pages |> shouldNotContainText "FullUsage"
    // the name heads the tool tip as the usage text writes it, a constructor under the name of its type, an operator in parentheses
    let heading name =
        sprintf "<divclass=\"member-tooltip\"><b>%s</b><br/><br/>" name

    pages |> shouldContainText (heading "this.Long" + "Parameters:")
    // a constructor is marked as one, other members are not
    pages
    |> shouldContainText
        "<b>OverloadedCalculator</b><spanclass=\"fsdocs-member-kind\">constructor</span><br/><br/>Parameters:"

    pages |> shouldContainText (heading "(+)")
    pages |> shouldContainText (heading "OverloadedCalculator.Create")
    pages |> shouldNotContainText (heading "``.ctor``")
    pages |> shouldContainText (heading "keepWhere")
    pages |> shouldContainText (heading "this.Item")
    renderedUsageText pages |> shouldContainText "this[index]"

    // a union case without fields has nothing to show but its name, so it has no tool tip
    pages |> shouldContainText (heading "WithField")
    pages |> shouldContainText "id=\"WithoutFields\""
    pages |> shouldNotContainText "<divclass=\"member-tooltip\"></div>"
    pages |> shouldNotContainText (heading "WithoutFields")

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs shows overloads as a group and generates a page for them`` (format: OutputFormat) =
    // Issue #585: the entity page shows an overload group as a single entry and a page is
    // generated for the group listing every overload.
    let library = testBin </> "TestLib3.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "TestLib3-overloads"

    let entityFile = sprintf "fslib-overloadedcalculator.%s" format.Extension
    let addPage = sprintf "fslib-overloadedcalculator-add-overloads.%s" format.Extension
    let computePage = sprintf "fslib-overloadedcalculator-compute-overloads.%s" format.Extension
    let createPage = sprintf "fslib-overloadedcalculator-create-overloads.%s" format.Extension
    let ctorPage = sprintf "fslib-overloadedcalculator-ctor-overloads.%s" format.Extension
    let opPlusPage = sprintf "fslib-overloadedcalculator-op-addition-overloads.%s" format.Extension

    files.ContainsKey(addPage) |> shouldEqual true
    files.ContainsKey(computePage) |> shouldEqual true
    files.ContainsKey(createPage) |> shouldEqual true
    files.ContainsKey(ctorPage) |> shouldEqual true
    // Overloaded operator gets a clean URL segment (not "-(-+-)-").
    files.ContainsKey(opPlusPage) |> shouldEqual true

    // A non-overloaded member gets no page of its own.
    files.ContainsKey(sprintf "fslib-overloadedcalculator-single-overloads.%s" format.Extension)
    |> shouldEqual false

    let entityText = files.[entityFile]
    let entityPlain = renderedUsageText entityText
    let addPageText = files.[addPage]

    // Every overload is documented on the group page, including per-overload parameters.
    addPageText |> shouldContainText "Adds two integers"
    addPageText |> shouldContainText "Adds three integers"
    addPageText |> shouldContainText "The third integer"

    // Overloads with different [category:] tags stay in one group with unique anchors.
    entityText |> shouldContainText "Categorized overload in Basic"
    entityText |> shouldContainText "Categorized overload in Advanced"

    // Inherited overloads from a documented base class link to the base class's real overload page.
    let derivedText = files.[sprintf "fslib-derivedcalculator.%s" format.Extension]

    derivedText
    |> shouldContainText (sprintf "fslib-overloadedcalculator-add-overloads%s#Add" format.ExtensionInUrl)

    // Inherited overloads from an external base class (not in the model) must not emit 404 overload links.
    let extDerivedText = files.[sprintf "fslib-externalbasederived.%s" format.Extension]
    extDerivedText |> shouldNotContainText "-overloads"

    // Every overload signature with its parameters is shown on the entity page.
    entityPlain |> shouldContainText "this.Add(x, y)"
    entityPlain |> shouldContainText "this.Add(x, y, z)"

    match format with
    | OutputFormat.Html ->
        // The row already lists every overload, so it must not claim there are others (#1390).
        entityText |> shouldNotContainText "other overload"
        entityText |> shouldContainText "All overloads"

        // The entity page links each overload signature to its anchor on the overload page.
        entityText
        |> shouldContainText "fslib-overloadedcalculator-add-overloads.html#Add\""

        entityText
        |> shouldContainText "fslib-overloadedcalculator-add-overloads.html#Add-2\""

        // Per-overload summaries are listed on the entity page.
        entityText |> shouldContainText "Adds two integers"
        entityText |> shouldContainText "Adds three integers"

        // Each overload has a row of its own, so its description sits next to its usage.
        let rowWith (text: string) =
            entityText.Split("<tr")
            |> Array.filter (fun row -> row.Contains text)
            |> Array.exactlyOne

        let firstAdd = rowWith "id=\"Add\""
        firstAdd |> shouldContainText "Adds two integers"
        firstAdd |> shouldNotContainText "Adds three integers"
        firstAdd |> shouldNotContainText "fsdocs-overload-continued"

        let secondAdd = rowWith "id=\"Add-2\""
        secondAdd |> shouldContainText "Adds three integers"
        secondAdd |> shouldNotContainText "Adds two integers"
        secondAdd |> shouldContainText "fsdocs-overload-continued"

        // The link to the overload page appears once per group, below the last overload.
        firstAdd |> shouldNotContainText "All overloads"
        secondAdd |> shouldContainText "All overloads"

        // Unique anchors for both Add and cross-category Compute overloads.
        countOccurrences "id=\"Add\"" entityText |> shouldEqual 1
        countOccurrences "id=\"Add-2\"" entityText |> shouldEqual 1
        countOccurrences "id=\"Compute\"" entityText |> shouldEqual 1
        countOccurrences "id=\"Compute-2\"" entityText |> shouldEqual 1
        countOccurrences "id=\"Add\"" addPageText |> shouldEqual 1
        countOccurrences "id=\"Add-2\"" addPageText |> shouldEqual 1
    | OutputFormat.Markdown ->
        entityText |> shouldContainText "Add (2 overloads)"
        entityText |> shouldContainText "View all 2 overloads"
        entityText |> shouldContainText "fslib-overloadedcalculator-add-overloads#Add"
        countOccurrences "<a name=\"Add\"></a>" entityText |> shouldEqual 1
        countOccurrences "<a name=\"Add-2\"></a>" entityText |> shouldEqual 1
        countOccurrences "<a name=\"Compute\"></a>" entityText |> shouldEqual 1
        countOccurrences "<a name=\"Compute-2\"></a>" entityText |> shouldEqual 1
        countOccurrences "<a name=\"Add\"></a>" addPageText |> shouldEqual 1
        countOccurrences "<a name=\"Add-2\"></a>" addPageText |> shouldEqual 1

[<Test>]
let ``Every code snippet on an API page has tool tips of its own`` () =
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] OutputFormat.Html false "TestLib3-snippet-tips"
    let page = files.["fslib-twoexamples.html"]

    let tips =
        Regex.Matches(page, "<div popover class=\"fsdocs-tip\" id=\"([^\"]+)\">(.*?)</div>", RegexOptions.Singleline)
        |> Seq.map (fun m -> m.Groups.[1].Value, m.Groups.[2].Value)
        |> Seq.toList

    tips |> List.map fst |> List.distinct |> shouldEqual (List.map fst tips)

    // The tool tip of a member repeats the docs of its parameters and result, but not their tips
    for name in [ "paramSample"; "returnSample" ] do
        Regex.Matches(page, $"<span[^>]*class=\"id\">%s{name}<").Count |> shouldEqual 2

        Regex.Matches(page, $"<span data-fsdocs-tip=[^>]*class=\"id\">%s{name}<").Count
        |> shouldEqual 1

    // The token in each example points at the tip that describes it
    for name in [ "firstExample"; "secondExample" ] do
        let trigger = Regex.Match(page, $"data-fsdocs-tip=\"([^\"]+)\"[^>]*>%s{name}<")
        trigger.Success |> shouldEqual true

        tips
        |> List.find (fun (id, _) -> id = trigger.Groups.[1].Value)
        |> snd
        |> shouldContainText name

[<Test>]
[<TestCaseSource("formats")>]
let ``A type with an attribute argument the compiler cannot represent keeps its page`` (format: OutputFormat) =
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] format false "TestLib3-attribute-argument"

    files.[(sprintf "fslib-withtypeargument.%s" format.Extension)]
    |> shouldContainText "A type with a type as an attribute argument"

[<Test>]
[<TestCaseSource("formats")>]
let ``Nothing links to a type without a page`` (format: OutputFormat) =
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] format false "TestLib3-no-page"

    files.ContainsKey(sprintf "fslib-typewithoutpage.%s" format.Extension)
    |> shouldEqual false

    files.ContainsKey(sprintf "fslib-compilerhiddentype.%s" format.Extension)
    |> shouldEqual false

    for KeyValue(_, page) in files do
        page |> shouldNotContainText "reference/fslib-typewithoutpage"
        page |> shouldNotContainText "reference/fslib-compilerhiddentype"
        page |> shouldNotContainText "reference/fslib-excludedmodule-buried"

    let page = files.[(sprintf "fslib-mentionstypewithoutpage.%s" format.Extension)]
    // The name stays, only the link goes
    page |> shouldContainText "A type that mentions TypeWithoutPage"
    page |> shouldContainText "reference/fslib-withtypeargument"

    match format with
    | OutputFormat.Html ->
        Regex.IsMatch(page, @"<td>\s*HiddenException\s*</td>") |> shouldEqual true
        Regex.IsMatch(page, @"<li>\s*HiddenException\s*</li>") |> shouldEqual true
        Regex.IsMatch(page, @"<li>\s*TypeWithoutPage\s*</li>") |> shouldEqual true
    | OutputFormat.Markdown ->
        page |> shouldContainText "HiddenException"
        Regex.IsMatch(page, @"\* HiddenException") |> shouldEqual true
        Regex.IsMatch(page, @"\* TypeWithoutPage") |> shouldEqual true

    // What is nested in an excluded top level module has a page, so the links stay
    page |> shouldContainText "reference/fslib-excludedmodule-inexcludedmodule"
    page |> shouldContainText "reference/fslib-excludedmodule-deep-indeep"

[<Test>]
[<TestCaseSource("formats")>]
let ``An unresolved reference shows its name without a link`` (format: OutputFormat) =
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] format false "TestLib3-unresolved"
    let page = files.[(sprintf "fslib-unresolvedreferences.%s" format.Extension)]

    for name in [ "MissingInline"; "MissingSeeAlso"; "MissingException" ] do
        page |> shouldContainText name

    page |> shouldNotContainText "!:"

    Regex.IsMatch(page, "dotnet/api/[^\") ]*missing", RegexOptions.IgnoreCase)
    |> shouldEqual false

[<Test>]
let ``Links agree with the pages that are generated`` ([<Values(true, false)>] publicOnly: bool) =
    let libraries =
        [
            "AttributesTestLib"
            "FsLib1"
            "FsLib2"
            "TestLib1"
            "TestLib2"
            "TestLib3"
            "crefLib1"
            "crefLib2"
            "csharpSupport"
        ]
        |> List.map (fun name -> testBin </> (name + ".dll") |> fullpath)

    let output = getOutputDir OutputFormat.Html $"links-agree-%b{publicOnly}"

    let inputs () =
        [ for library in libraries -> ApiDocInput.FromFile(library, publicOnly = publicOnly) ]

    ApiDocs.GenerateHtml(
        inputs (),
        output,
        collectionName = "Collection",
        template = docTemplate OutputFormat.Html,
        substitutions = substitutions,
        libDirs = [ testBin ],
        root = "/"
    )
    |> ignore

    let model =
        ApiDocs.GenerateModel(
            inputs (),
            collectionName = "Collection",
            substitutions = substitutions,
            libDirs = [ testBin ],
            root = "/"
        )

    let withoutLink =
        [
            for info in model.EntityInfos do
                match model.Resolver.TryResolveEntity info.Entity.Symbol with
                | Some(CrefReference.Internal _) -> ()
                | _ -> info.Entity.UrlBaseName
        ]

    withoutLink |> shouldEqual []

    let pages =
        Directory.GetFiles(output </> "reference", "*.html")
        |> Array.map Path.GetFileName
        |> Set.ofArray

    let deadLinks =
        [
            for file in Directory.GetFiles(output </> "reference", "*.html") do
                for link in Regex.Matches(File.ReadAllText file, "href=\"/reference/([^\"#]+)") do
                    if not (pages.Contains link.Groups.[1].Value) then
                        Path.GetFileName file, link.Groups.[1].Value
        ]

    deadLinks |> List.distinct |> shouldEqual []

[<Test>]
let ``The search index only holds what the pages show`` () =
    let library = testBin </> "TestLib3.dll" |> fullpath

    let model =
        ApiDocs.GenerateModel(
            [ ApiDocInput.FromFile(library) ],
            collectionName = "Collection",
            substitutions = substitutions,
            libDirs = [ root ]
        )

    let titles = ApiDocs.SearchIndexEntriesForModel model |> Array.map (fun e -> e.title)

    titles |> Array.contains "MentionsTypeWithoutPage.Visible" |> shouldEqual true
    titles |> Array.contains "OverloadedCalculator Constructor" |> shouldEqual true

    titles
    |> Array.filter (fun title ->
        title.Contains ".ctor"
        || title.StartsWith("TypeWithoutPage", StringComparison.Ordinal)
        || title.StartsWith("CompilerHiddenType", StringComparison.Ordinal)
        || title = "MentionsTypeWithoutPage.LeftOut"
        || title = "MentionsTypeWithoutPage.Outdated")
    |> shouldEqual [||]

[<Test>]
let ``The og:url of an API page is the URL of the page`` () =
    let library = testBin </> "TestLib3.dll" |> fullpath
    let files = generateApiDocs [ library ] OutputFormat.Html false "TestLib3-og-url"

    for KeyValue(name, page) in files do
        page |> shouldNotContainText "{{fsdocs-source-basename}}"
        page |> shouldContainText (sprintf "reference/%s\">" name)

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs excludes items`` (format: OutputFormat) =
    let library = testBin </> "TestLib3.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "TestLib3"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldContainText "Returns unit"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeOmitted"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcluded1"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcluded2"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcluded3"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcluded4"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcluded5"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcluded6"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcluded7"

    files.[(sprintf "fslib-partiallydocumented.%s" format.Extension)]
    |> shouldNotContainText "shouldBeExcludedCompilerHidden"

    // We can only expect a warning for "wishItWasExcluded1" & "WishItWasExcluded2"

    files.ContainsKey(sprintf "fslib-partiallydocumented-notdocumented1.%s" format.Extension)
    |> shouldEqual false

    files.ContainsKey(sprintf "fslib-partiallydocumented-notdocumented2.%s" format.Extension)
    |> shouldEqual false

    files.ContainsKey(sprintf "fslib-partiallydocumented-notdocumented3.%s" format.Extension)
    |> shouldEqual false

    files.ContainsKey(sprintf "fslib-undocumentedmodule.%s" format.Extension)
    |> shouldEqual false

    files.ContainsKey(sprintf "test-dom.%s" format.Extension) |> shouldEqual true

    files.ContainsKey(sprintf "test-dom-domaction.%s" format.Extension)
    |> shouldEqual false

    files.[(sprintf "test-dom.%s" format.Extension)]
    |> shouldNotContainText "DomAction"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs works on sample Deedle assembly`` (format: OutputFormat) =
    let library = root </> "files" </> "Deedle.dll"
    let output = getOutputDir format "Deedle"

    let input =
        ApiDocInput.FromFile(
            library,
            mdcomments = true,
            sourceRepo = "https://github.com/fslaborg/Deedle/",
            sourceFolder = "c:/dev/FSharp.DataFrame"
        )

    let _model, _index =
        DocsGenerator(format)
            .Run(
                [ input ],
                output,
                collectionName = "Deedle",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = [ testBin ]
            )

    let files = Directory.GetFiles(output </> "reference")

    let optIndex = files |> Seq.tryFind (fun s -> s.EndsWith(sprintf "index.%s" format.Extension))

    optIndex.IsSome |> shouldEqual true

    let optSeriesMod = files |> Seq.tryFind (fun s -> s.Contains "seriesmodule")

    optSeriesMod.IsSome |> shouldEqual true

[<Test; Ignore "Ignore by default to make tests run reasonably fast">]
[<TestCaseSource("formats")>]
let ``ApiDocs works on sample FAKE assembly`` (format: OutputFormat) =
    let library = root </> "files" </> "FAKE" </> "FakeLib.dll"

    let output = getOutputDir format "FakeLib"

    let input = ApiDocInput.FromFile(library, mdcomments = true)

    let _model, _index =
        DocsGenerator(format)
            .Run(
                [ input ],
                output,
                collectionName = "FAKE",
                template = docTemplate format,
                substitutions = substitutions
            )

    let files = Directory.GetFiles(output </> "reference")

    files |> Seq.length |> shouldEqual 166

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs works on two sample F# assemblies`` (format: OutputFormat) =
    let libraries = [ testBin </> "FsLib1.dll"; testBin </> "FsLib2.dll" ]

    let output = getOutputDir format "FsLib12"

    let inputs = [ for lib in libraries -> ApiDocInput.FromFile(lib, mdcomments = true, substitutions = substitutions) ]

    let _model, searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "FsLib",
                template = docTemplate format,
                root = "http://root.io/root/",
                substitutions = substitutions,
                libDirs = [ testBin ]
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    // Check that all comments appear in the output
    files.[(sprintf "fslib-class.%s" format.Extension)]
    |> shouldContainText "Readonly int property"

    files.[(sprintf "fslib-record.%s" format.Extension)]
    |> shouldContainText "This is name"

    files.[(sprintf "fslib-record.%s" format.Extension)]
    |> shouldContainText "Additional member"

    files.[(sprintf "fslib-union.%s" format.Extension)]
    |> shouldContainText "Hello of int"

    // The compiler-generated `IsCase` union case testers are not documented (#1313)
    files.[(sprintf "fslib-union.%s" format.Extension)]
    |> shouldNotContainText "IsHello"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "Sample class"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "Union sample"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "Record sample"

    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText "Somewhat nested type"

    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText "Somewhat nested module"

    files.[(sprintf "fslib-nested-nestedtype.%s" format.Extension)]
    |> shouldContainText "Very nested member"

    files.[(sprintf "fslib-nested-submodule.%s" format.Extension)]
    |> shouldContainText "Very nested field"

    // Check that union fields are correctly generated. `string` is a postfix FSharp.Core
    // type abbreviation (for System.String) and, per #1316, is now hyperlinked like any
    // other resolvable type constructor.
    files.[(sprintf "fslib-union.%s" format.Extension)]
    |> shouldContainText
        "<span>World(<span><a href=\"https://learn.microsoft.com/dotnet/api/system.string\">string</a>,&#32;int</span>)</span>"

    files.[(sprintf "fslib-union.%s" format.Extension)]
    |> shouldContainText
        "<span>Naming(<span>rate,&#32;<a href=\"https://learn.microsoft.com/dotnet/api/system.string\">string</a></span>)</span>"

    // Check that operators are encoded

    // arg0 <&> arg1
    files[$"fslib-operatorswithfsi.%s{format.Extension}"]
    |> shouldContainText "arg0&#32;&lt;&amp;&gt;&#32;arg1"

    // x ?<? y
    files[$"fslib-operatorswithfsi.%s{format.Extension}"]
    |> shouldContainText "x&#32;?&lt;?&#32;y"

    // <?arg0
    files[$"fslib-operatorswithfsi.%s{format.Extension}"]
    |> shouldContainText "&lt;?arg0"

    // <?>x
    files[$"fslib-operatorswithfsi.%s{format.Extension}"]
    |> shouldContainText "&lt;?&gt;x"

    (* This may be addressed in a separate issue or removed if not an issue.
  // Check that implict cast operator is generated correctly
  files.[(sprintf "fslib-space-missing-implicit-cast.%s" format.Extension)] |> shouldContainText "<code><span>op_Implicit&#32;<span>source</span></span></code>"
  files.[(sprintf "fslib-space-missing-implicit-cast.%s" format.Extension)] |> match format with
                                                                               | Html -> shouldContainText "<code><span>!|>&#32;<span>value</span></span></code>"
                                                                               | Markdown -> shouldContainText "<code><span>!&#124;>&#32;<span>value</span></span></code>"
  *)

    (*
  // Check that methods with no arguments are correctly generated (#113)
  files.[(sprintf "fslib-record.%s" format.Extension)] |> shouldNotContainText "Foo2(arg1)"
  files.[(sprintf "fslib-record.%s" format.Extension)] |> shouldContainText "Foo2()"
  files.[(sprintf "fslib-record.%s" format.Extension)] |> shouldContainText "Signature"
  files.[(sprintf "fslib-record.%s" format.Extension)] |> shouldContainText "unit -&gt; int"
  files.[(sprintf "fslib-class.%s" format.Extension)] |> shouldContainText "Class()"
  files.[(sprintf "fslib-class.%s" format.Extension)] |> shouldContainText "unit -&gt; Class"

  // Check that properties are correctly generated (#114)
  files.[(sprintf "fslib-class.%s" format.Extension)] |> removeWhiteSpace |> shouldNotContainText ">this.Member(arg1)<"
  files.[(sprintf "fslib-class.%s" format.Extension)] |> removeWhiteSpace |> shouldNotContainText ">this.Member()<"
  files.[(sprintf "fslib-class.%s" format.Extension)] |> removeWhiteSpace |> shouldContainText ">this.Member<"
  files.[(sprintf "fslib-class.%s" format.Extension)] |> shouldNotContainText "unit -&gt; int"
  //files.[(sprintf "fslib-class.%s" format.Extension)] |> shouldContainText "Signature:"

  // Check that formatting is correct
  files.[(sprintf "fslib-test_issue472_r.%s" format.Extension)] |> shouldContainText "Test_Issue472_R.fmultipleargs x y"
  files.[(sprintf "fslib-test_issue472_r.%s" format.Extension)] |> shouldContainText "Test_Issue472_R.ftupled(x, y)"
  files.[(sprintf "fslib-test_issue472.%s" format.Extension)] |> shouldContainText "fmultipleargs x y"
  files.[(sprintf "fslib-test_issue472.%s" format.Extension)] |> shouldContainText "ftupled(x, y)"

*)
    let indxTxt = System.Text.Json.JsonSerializer.Serialize searchIndex

    // Test a few entries in the search index
    indxTxt |> shouldContainText "\"uri\""
    indxTxt |> shouldContainText "\"content\""
    indxTxt |> shouldContainText "\"title\""

    indxTxt
    |> shouldContainText (
        sprintf "http://root.io/root/reference/fslib-nested-submodule-verynestedtype%s#Member" format.ExtensionInUrl
    )

    indxTxt
    |> shouldContainText (sprintf "http://root.io/root/reference/fslib-test_issue472_t%s#MultArg" format.ExtensionInUrl)

    indxTxt |> shouldContainText """ITest_Issue229.Name \nName \n"""

[<Test>]
[<TestCaseSource("formats")>]
let ``Namespace summary generation works on two sample F# assemblies using XML docs`` (format: OutputFormat) =
    let libraries = [ testBin </> "TestLib1.dll"; testBin </> "TestLib2.dll" ]

    let output = getOutputDir format "TestLib12_Namespaces"

    let inputs =
        [ for lib in libraries -> ApiDocInput.FromFile(lib, mdcomments = false, substitutions = substitutions) ]

    let _model, _searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "TestLibs",
                template = docTemplate format,
                root = "http://root.io/root/",
                substitutions = substitutions,
                libDirs = [ testBin ]
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    files.[(sprintf "index.%s" format.Extension)]
    |> shouldContainText "FsLib is a good namespace"

    files.[(sprintf "index.%s" format.Extension)]
    |> shouldNotContainText "I tell you again FsLib is good"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "FsLib is a good namespace"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "I tell you again FsLib is good"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs model generation works on two sample F# assemblies`` (_format: OutputFormat) =
    let libraries = [ testBin </> "FsLib1.dll"; testBin </> "FsLib2.dll" ]

    let inputs = [ for lib in libraries -> ApiDocInput.FromFile(lib, mdcomments = true) ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    model.Collection.Assemblies.Length |> shouldEqual 2

    model.Collection.Assemblies.[0].Name |> shouldEqual "FsLib1"

    model.Collection.Assemblies.[1].Name |> shouldEqual "FsLib2"

    model.Collection.Namespaces.Length |> shouldEqual 1

    model.Collection.Namespaces.[0].Name |> shouldEqual "FsLib"

    model.Collection.Namespaces.[0].Entities
    |> List.filter (fun c -> c.IsTypeDefinition)
    |> function
        | x -> x.Length |> shouldEqual 13

    let assemblies = [ for t in model.Collection.Namespaces.[0].Entities -> t.Assembly.Name ]

    assemblies |> List.distinct |> List.sort |> shouldEqual [ "FsLib1"; "FsLib2" ]

[<Test>]
let ``ApiDocs ReturnInfo.ReturnType is Some for properties with setters (issue 734)`` () =
    let libraries = [ testBin </> "FsLib2.dll" ]
    let inputs = [ for lib in libraries -> ApiDocInput.FromFile(lib, mdcomments = true) ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let typeEntity =
        model.Collection.Namespaces.[0].Entities
        |> List.find (fun e -> e.Name = "Test_Issue734")

    let members = typeEntity.AllMembers

    let getReturnType name =
        members
        |> List.tryFind (fun m -> m.Name = name)
        |> Option.bind (fun m -> m.ReturnInfo.ReturnType)

    // Getter-only: ReturnType should be Some string
    getReturnType "GetterOnly" |> Option.isSome |> shouldEqual true

    // Getter+setter: ReturnType should be Some string
    getReturnType "GetterAndSetter" |> Option.isSome |> shouldEqual true

    // Setter-only: ReturnType should be Some string (value type)
    getReturnType "SetterOnly" |> Option.isSome |> shouldEqual true

[<Test>]
let ``ApiDocs InheritedMembers is populated for derived types (issue 590)`` () =
    let libraries = [ testBin </> "FsLib2.dll" ]
    let inputs = [ for lib in libraries -> ApiDocInput.FromFile(lib, mdcomments = false) ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let derivedEntity =
        model.Collection.Namespaces.[0].Entities
        |> List.tryFind (fun e -> e.Name = "DerivedClassForInheritance")

    derivedEntity.IsSome |> shouldEqual true

    let inherited = derivedEntity.Value.InheritedMembers

    // Should have at least one inherited group (from BaseClassForInheritance)
    inherited.IsEmpty |> shouldEqual false

    let _, members = inherited.[0]

    let memberNames = members |> List.map (fun m -> m.Name) |> List.sort
    memberNames |> shouldContain "BaseMethod"
    memberNames |> shouldContain "BaseStaticMethod"

[<Test>]
let ``ApiDocs reads comments of type abbreviations to tuples, lists and BCL types (issue 1314)`` () =
    let libraries = [ testBin </> "FsLib2.dll" ]

    // warn=true is what triggers the cross-reference lookup that used to throw
    let inputs = [ for lib in libraries -> ApiDocInput.FromFile(lib, mdcomments = false, warn = true) ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let abbreviations =
        model.Collection.Namespaces.[0].Entities
        |> List.find (fun e -> e.Name = "Abbreviations")

    let find name =
        abbreviations.NestedEntities |> List.find (fun e -> e.Name = name)

    let expectations =
        [
            "Position01", "A position as a zero-based line and column"
            "LongIdent", "A long identifier"
            "FileName", "A file name"
        ]

    for name, summary in expectations do
        let entity = find name
        entity.Comment.Summary.HtmlText |> shouldContainText summary
        entity.AbbreviatedType.IsSome |> shouldEqual true
        // An abbreviation declares no members; the target type's members must not leak in
        entity.AllMembers |> shouldEqual []

[<Test>]
let ``ApiDocs reads comments of members returning a function-type abbreviation (issue 1327)`` () =
    let libraries = [ testBin </> "FsLib2.dll" ]
    let inputs = [ for lib in libraries -> ApiDocInput.FromFile(lib, mdcomments = false, warn = true) ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let entity =
        model.Collection.Namespaces.[0].Entities
        |> List.find (fun e -> e.Name = "FunctionTypeAbbreviations")

    let find name =
        entity.AllMembers |> List.find (fun m -> m.Name = name)

    // Formatting the return type used to throw, which dropped the comment of the whole member
    let makeLoader = find "makeLoader"
    makeLoader.Comment.Summary.HtmlText |> shouldContainText "Returns a loader"

    let returnTypeHtml (m: ApiDocMember) =
        m.ReturnInfo.ReturnType |> Option.map (fun (_, html) -> html.HtmlText)

    // The abbreviation is shown under its own name, not expanded into its target type
    returnTypeHtml makeLoader |> Option.get |> shouldContainText "IsPathIgnored"

    // A generic abbreviation carries two type arguments, which are not a domain and a range
    let lookupTransform = find "lookupTransform"
    lookupTransform.Comment.Summary.HtmlText |> shouldContainText "Returns a lookup"
    returnTypeHtml lookupTransform |> Option.get |> shouldContainText "Transform"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs renders inherited members section in output (issue 590)`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath
    let files = generateApiDocs [ library ] format false "FsLib2_inherited"

    let derivedKey = files.Keys |> Seq.tryFind (fun k -> k.Contains("derivedclassforinheritance"))

    derivedKey.IsSome |> shouldEqual true

    files.[derivedKey.Value] |> shouldContainText "Inherited"
    files.[derivedKey.Value] |> shouldContainText "BaseClassForInheritance"
    files.[derivedKey.Value] |> shouldContainText "BaseMethod"
    files.[derivedKey.Value] |> shouldContainText "BaseStaticMethod"

[<Test>]
let ``ApiDocs ShowInheritedMembers false suppresses InheritedMembers on model (issue 590)`` () =
    let libraries = [ testBin </> "FsLib2.dll" ]

    let inputs =
        [
            for lib in libraries ->
                { ApiDocInput.FromFile(lib, mdcomments = false) with
                    ShowInheritedMembers = false
                }
        ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let derivedEntity =
        model.Collection.Namespaces.[0].Entities
        |> List.tryFind (fun e -> e.Name = "DerivedClassForInheritance")

    derivedEntity.IsSome |> shouldEqual true

    // With ShowInheritedMembers = false the inherited list should be empty
    derivedEntity.Value.InheritedMembers.IsEmpty |> shouldEqual true

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs ShowInheritedMembers false suppresses inherited section in output (issue 590)`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath
    let output = getOutputDir format "FsLib2_no_inherited"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                ShowInheritedMembers = false
            }
        ]

    let _metadata =
        DocsGenerator(format)
            .Run(
                inputs,
                output = output,
                collectionName = "Collection",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = [ root ]
            )

    let fileNames = Directory.GetFiles(output </> "reference")
    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]
    let derivedKey = files.Keys |> Seq.tryFind (fun k -> k.Contains("derivedclassforinheritance"))

    derivedKey.IsSome |> shouldEqual true

    // The inherited-from section should NOT appear
    files.[derivedKey.Value] |> shouldNotContainText "Inherited from"
    // The base class's members should not appear as inherited
    files.[derivedKey.Value] |> shouldNotContainText "BaseMethod"

[<Test>]
let ``ApiDocs TypeConstraintDisplayMode None hides constraints on model`` () =
    let library = testBin </> "FsLib2.dll"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                TypeConstraintDisplayMode = TypeConstraintDisplayMode.None
            }
        ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let constraintModule =
        model.Collection.Namespaces
        |> List.collect (fun ns -> ns.Entities)
        |> List.tryFind (fun e -> e.Name = "TypeConstraintTests")

    constraintModule.IsSome |> shouldEqual true

    let requiresEqualityMember =
        constraintModule.Value.ValuesAndFuncs
        |> List.tryFind (fun m -> m.Name = "requiresEquality")

    requiresEqualityMember.IsSome |> shouldEqual true
    requiresEqualityMember.Value.Constraints |> shouldEqual []

[<Test>]
let ``ApiDocs TypeConstraintDisplayMode Short shows constraints inline (default)`` () =
    let library = testBin </> "FsLib2.dll"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                TypeConstraintDisplayMode = TypeConstraintDisplayMode.Short
            }
        ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let constraintModule =
        model.Collection.Namespaces
        |> List.collect (fun ns -> ns.Entities)
        |> List.tryFind (fun e -> e.Name = "TypeConstraintTests")

    constraintModule.IsSome |> shouldEqual true

    let requiresEqualityMember =
        constraintModule.Value.ValuesAndFuncs
        |> List.tryFind (fun m -> m.Name = "requiresEquality")

    requiresEqualityMember.IsSome |> shouldEqual true
    requiresEqualityMember.Value.Constraints |> shouldNotEqual []

    requiresEqualityMember.Value.TypeConstraintDisplayMode
    |> shouldEqual TypeConstraintDisplayMode.Short

    // FormatTypeConstraints returns full form "'T : equality"
    requiresEqualityMember.Value.FormatTypeConstraints.IsSome |> shouldEqual true

    requiresEqualityMember.Value.FormatTypeConstraints.Value
    |> shouldContainText "equality"

    // FormatShortTypeConstraints returns abbreviated form "equality" (no type-variable prefix)
    requiresEqualityMember.Value.FormatShortTypeConstraints.IsSome
    |> shouldEqual true

    requiresEqualityMember.Value.FormatShortTypeConstraints.Value
    |> shouldEqual "equality"

    let requiresComparisonMember =
        constraintModule.Value.ValuesAndFuncs
        |> List.tryFind (fun m -> m.Name = "requiresComparison")

    requiresComparisonMember.IsSome |> shouldEqual true
    requiresComparisonMember.Value.Constraints |> shouldNotEqual []

    requiresComparisonMember.Value.FormatShortTypeConstraints.Value
    |> shouldEqual "comparison"

[<Test>]
let ``ApiDocs TypeConstraintDisplayMode Short FormatShortTypeConstraints abbreviates constraints correctly`` () =
    let library = testBin </> "FsLib2.dll"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                TypeConstraintDisplayMode = TypeConstraintDisplayMode.Short
            }
        ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let constraintModule =
        model.Collection.Namespaces
        |> List.collect (fun ns -> ns.Entities)
        |> List.tryFind (fun e -> e.Name = "TypeConstraintTests")

    constraintModule.IsSome |> shouldEqual true

    // Coercion constraint: FormatShortTypeConstraints should give ":> System.IComparable"
    let requiresCoercionMember =
        constraintModule.Value.ValuesAndFuncs
        |> List.tryFind (fun m -> m.Name = "requiresCoercion")

    requiresCoercionMember.IsSome |> shouldEqual true
    requiresCoercionMember.Value.Constraints |> shouldNotEqual []

    // Full form contains the type variable prefix
    requiresCoercionMember.Value.FormatTypeConstraints.Value
    |> shouldContainText ":>"

    // Short form strips the type variable prefix but keeps the operator
    requiresCoercionMember.Value.FormatShortTypeConstraints.Value
    |> shouldContainText ":>"

    requiresCoercionMember.Value.FormatShortTypeConstraints.Value
    |> shouldContainText "IComparable"

    // FormatShortTypeConstraints should NOT contain the type variable prefix "'T"
    requiresCoercionMember.Value.FormatShortTypeConstraints.Value
    |> shouldNotContainText "'T"

    // Struct constraint
    let requiresStructMember =
        constraintModule.Value.ValuesAndFuncs
        |> List.tryFind (fun m -> m.Name = "requiresStruct")

    requiresStructMember.IsSome |> shouldEqual true

    requiresStructMember.Value.Constraints |> shouldNotEqual []

    requiresStructMember.Value.FormatShortTypeConstraints.Value
    |> shouldContainText "struct"

    requiresStructMember.Value.FormatShortTypeConstraints.Value
    |> shouldNotContainText "'T"

[<Test>]
let ``ApiDocs TypeConstraintDisplayMode Full shows constraints in separate section`` () =
    let library = testBin </> "FsLib2.dll"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                TypeConstraintDisplayMode = TypeConstraintDisplayMode.Full
            }
        ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let constraintModule =
        model.Collection.Namespaces
        |> List.collect (fun ns -> ns.Entities)
        |> List.tryFind (fun e -> e.Name = "TypeConstraintTests")

    constraintModule.IsSome |> shouldEqual true

    let requiresEqualityMember =
        constraintModule.Value.ValuesAndFuncs
        |> List.tryFind (fun m -> m.Name = "requiresEquality")

    requiresEqualityMember.IsSome |> shouldEqual true
    requiresEqualityMember.Value.Constraints |> shouldNotEqual []

    requiresEqualityMember.Value.TypeConstraintDisplayMode
    |> shouldEqual TypeConstraintDisplayMode.Full

    // Full mode: FormatTypeConstraints gives full form "'T : equality" (with type-variable prefix)
    requiresEqualityMember.Value.FormatTypeConstraints.Value
    |> shouldContainText "'T"

    requiresEqualityMember.Value.FormatTypeConstraints.Value
    |> shouldContainText "equality"

[<Test>]
let ``ApiDocs TypeConstraintDisplayMode default is Short`` () =
    let library = testBin </> "FsLib2.dll"

    // Use default - should be Short
    let inputs = [ ApiDocInput.FromFile(library, mdcomments = false) ]

    let model =
        ApiDocs.GenerateModel(inputs, collectionName = "FsLib", substitutions = substitutions, libDirs = [ testBin ])

    let constraintModule =
        model.Collection.Namespaces
        |> List.collect (fun ns -> ns.Entities)
        |> List.tryFind (fun e -> e.Name = "TypeConstraintTests")

    constraintModule.IsSome |> shouldEqual true

    let requiresEqualityMember =
        constraintModule.Value.ValuesAndFuncs
        |> List.tryFind (fun m -> m.Name = "requiresEquality")

    requiresEqualityMember.IsSome |> shouldEqual true
    // Default is Short - constraints are computed
    requiresEqualityMember.Value.TypeConstraintDisplayMode
    |> shouldEqual TypeConstraintDisplayMode.Short

    requiresEqualityMember.Value.Constraints |> shouldNotEqual []

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs TypeConstraintDisplayMode Short renders 'requires' form inline in output`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath
    let output = getOutputDir format "FsLib2_constraints_short"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                TypeConstraintDisplayMode = TypeConstraintDisplayMode.Short
            }
        ]

    let _metadata =
        DocsGenerator(format)
            .Run(
                inputs,
                output = output,
                collectionName = "Collection",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = [ root ]
            )

    let fileNames = Directory.GetFiles(output </> "reference")
    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]
    // Find the module page specifically (not sub-type pages like comparisonwrapper)
    let constraintKey =
        files.Keys
        |> Seq.tryFind (fun k -> k.Contains("typeconstrainttests") && not (k.Contains("comparisonwrapper")))

    constraintKey.IsSome |> shouldEqual true

    // Short mode: '(requires ...)' clause should appear inline with type parameters
    files.[constraintKey.Value] |> shouldContainText "requires"
    // Short mode shows specific constraint keywords
    files.[constraintKey.Value] |> shouldContainText "equality"
    files.[constraintKey.Value] |> shouldContainText "comparison"
    // Should NOT have a separate "Constraints:" label
    if format = Html then
        files.[constraintKey.Value] |> shouldNotContainText "Constraints:"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs TypeConstraintDisplayMode Full renders separate Constraints section in output`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath
    let output = getOutputDir format "FsLib2_constraints_full"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                TypeConstraintDisplayMode = TypeConstraintDisplayMode.Full
            }
        ]

    let _metadata =
        DocsGenerator(format)
            .Run(
                inputs,
                output = output,
                collectionName = "Collection",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = [ root ]
            )

    let fileNames = Directory.GetFiles(output </> "reference")
    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]
    // Find the module page specifically (not sub-type pages like comparisonwrapper)
    let constraintKey =
        files.Keys
        |> Seq.tryFind (fun k -> k.Contains("typeconstrainttests") && not (k.Contains("comparisonwrapper")))

    constraintKey.IsSome |> shouldEqual true

    // Full mode: "Constraints:" label should appear in HTML output
    if format = Html then
        files.[constraintKey.Value] |> shouldContainText "Constraints:"
        // Full mode shows constraints with type-variable prefix like "'T : equality"
        files.[constraintKey.Value] |> shouldContainText "equality"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs TypeConstraintDisplayMode None renders no constraint information in output`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath
    let output = getOutputDir format "FsLib2_constraints_none"

    let inputs =
        [
            { ApiDocInput.FromFile(library, mdcomments = false) with
                TypeConstraintDisplayMode = TypeConstraintDisplayMode.None
            }
        ]

    let _metadata =
        DocsGenerator(format)
            .Run(
                inputs,
                output = output,
                collectionName = "Collection",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = [ root ]
            )

    let fileNames = Directory.GetFiles(output </> "reference")
    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]
    // Find the module page specifically (not sub-type pages like comparisonwrapper)
    let constraintKey =
        files.Keys
        |> Seq.tryFind (fun k -> k.Contains("typeconstrainttests") && not (k.Contains("comparisonwrapper")))

    constraintKey.IsSome |> shouldEqual true

    // None mode: no "Constraints:", no constraint keywords from type params section
    if format = Html then
        files.[constraintKey.Value] |> shouldNotContainText "Constraints:"


    let libraries = [ testBin </> "FsLib1.dll"; testBin </> "FsLib2.dll" ] |> fullpaths

    let inputs =
        [
            for lib in libraries ->
                ApiDocInput.FromFile(
                    lib,
                    mdcomments = true,
                    sourceRepo = "https://github.com/fsprojects/FSharp.Formatting/tree/master",
                    sourceFolder = (root </> "../..")
                )
        ]

    let output = getOutputDir format "FsLib12_SourceLinks"

    printfn "Output: %s" output

    let _model, _searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "FsLib",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = ([ testBin ] |> fullpaths)
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    let onlyInHtml value =
        match format with
        | Html -> value
        | Markdown -> ""

    files.[(sprintf "fslib-class.%s" format.Extension)]
    |> shouldContainText ("fsdocs-source-link" |> onlyInHtml)

    files.[(sprintf "fslib-class.%s" format.Extension)]
    |> shouldContainText
        "https://github.com/fsprojects/FSharp.Formatting/tree/master/tests/FSharp.ApiDocs.Tests/files/FsLib2/Library2.fs#L"

    files.[(sprintf "fslib-record.%s" format.Extension)]
    |> shouldContainText ("fsdocs-source-link" |> onlyInHtml)

    files.[(sprintf "fslib-record.%s" format.Extension)]
    |> shouldContainText
        "https://github.com/fsprojects/FSharp.Formatting/tree/master/tests/FSharp.ApiDocs.Tests/files/FsLib1/Library1.fs#L"

    files.[(sprintf "fslib-union.%s" format.Extension)]
    |> shouldContainText ("fsdocs-source-link" |> onlyInHtml)

    files.[(sprintf "fslib-union.%s" format.Extension)]
    |> shouldContainText
        "https://github.com/fsprojects/FSharp.Formatting/tree/master/tests/FSharp.ApiDocs.Tests/files/FsLib1/Library1.fs#L"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs test that cref generation works`` (format: OutputFormat) =
    let libraries =
        [
            testBin </> "crefLib1.dll"
            testBin </> "crefLib2.dll"
            testBin </> "crefLib3.dll"
            testBin </> "crefLib4.dll"
        ]
        |> fullpaths

    let output = getOutputDir format "crefLibs"
    printfn "Output: %s" output

    let inputs =
        [
            for lib in libraries ->
                ApiDocInput.FromFile(
                    lib,
                    sourceRepo = "https://github.com/fsprojects/FSharp.Formatting/tree/master",
                    sourceFolder = (__SOURCE_DIRECTORY__ </> "../.."),
                    mdcomments = false
                )
        ]

    let _model, _searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "CrefLibs",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = ([ testBin ] |> fullpaths)
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    // C# tests
    // reference class in same assembly
    files.[(sprintf "creflib4-class1.%s" format.Extension)]
    |> shouldContainText "Class2"

    files.[(sprintf "creflib4-class1.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib4-class2%s" format.ExtensionInUrl)
    // reference to another assembly
    files.[(sprintf "creflib4-class2.%s" format.Extension)]
    |> shouldContainText "Class1"

    files.[(sprintf "creflib4-class2.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib1-class1%s" format.ExtensionInUrl)
    // + no crash on unresolved reference.

    files.[(sprintf "creflib4-class2.%s" format.Extension)]
    |> shouldContainText "Unknown__Reference"

    // reference to a member works.
    files.[(sprintf "creflib4-class3.%s" format.Extension)]
    |> shouldContainText "Class2.Other"

    files.[(sprintf "creflib4-class3.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib4-class2%s" format.ExtensionInUrl)

    // references to members work and give correct links
    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf "<a href=\"/reference/creflib2-class2%s#Other\">Class2.Other</a>" format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf "and <a href=\"/reference/creflib2-class2%s#Method0\">Class2.Method0</a>" format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf "and <a href=\"/reference/creflib2-class2%s#Method1\">Class2.Method1</a>" format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf "and <a href=\"/reference/creflib2-class2%s#Method2\">Class2.Method2</a>" format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf "and <a href=\"/reference/creflib2-genericclass2-1%s\">GenericClass2</a>" format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "and <a href=\"/reference/creflib2-genericclass2-1%s#Property\">GenericClass2.Property</a>"
            format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "and <a href=\"/reference/creflib2-genericclass2-1%s#NonGenericMethod\">GenericClass2.NonGenericMethod</a>"
            format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "and <a href=\"/reference/creflib2-genericclass2-1%s#GenericMethod\">GenericClass2.GenericMethod</a>"
            format.ExtensionInUrl
    )

    // references to non-existent members where the type resolves give an approximation
    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf "and <a href=\"/reference/creflib2-class2%s\">Class2.NotExistsProperty</a>" format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class3.%s" format.Extension)]
    |> shouldContainText (
        sprintf "and <a href=\"/reference/creflib2-class2%s\">Class2.NotExistsMethod</a>" format.ExtensionInUrl
    )

    // reference to a corelib class works.
    files.[(sprintf "creflib4-class4.%s" format.Extension)]
    |> shouldContainText "Assembly"

    files.[(sprintf "creflib4-class4.%s" format.Extension)]
    |> shouldContainText "https://learn.microsoft.com/dotnet/api/system.reflection.assembly"

    // F# tests (at least we not not crash for them, compiler doesn't resolve anything)
    // reference class in same assembly
    files.[(sprintf "creflib2-class1.%s" format.Extension)]
    |> shouldContainText "Class2"
    // tolerant resolution: unqualified type name now resolves within the same assembly set
    files.[(sprintf "creflib2-class1.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib2-class2%s" format.ExtensionInUrl)
    // reference to another assembly
    files.[(sprintf "creflib2-class2.%s" format.Extension)]
    |> shouldContainText "Class1"
    //files.[(sprintf "creflib2-class2.%s" format.Extension)] |> shouldContainText (sprintf "creflib1-class1%s" format.ExtensionInUrl)
    files.[(sprintf "creflib2-class2.%s" format.Extension)]
    |> shouldContainText "Unknown__Reference"

    files.[(sprintf "creflib2-class4.%s" format.Extension)]
    |> shouldContainText "Assembly"
    //files.[(sprintf "creflib2-class4.%s" format.Extension)] |> shouldContainText "https://learn.microsoft.com/dotnet/api/system.reflection.assembly"

    // F# tests (fully quallified)
    // reference class in same assembly
    files.[(sprintf "creflib2-class5.%s" format.Extension)]
    |> shouldContainText "Class2"

    files.[(sprintf "creflib2-class5.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib2-class2%s" format.ExtensionInUrl)
    // reference to another assembly
    files.[(sprintf "creflib2-class6.%s" format.Extension)]
    |> shouldContainText "Class1"

    files.[(sprintf "creflib2-class6.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib1-class1%s" format.ExtensionInUrl)

    files.[(sprintf "creflib2-class6.%s" format.Extension)]
    |> shouldContainText "Unknown__Reference"

    files.[(sprintf "creflib2-class7.%s" format.Extension)]
    |> shouldContainText "Class2.Other"

    files.[(sprintf "creflib2-class7.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib2-class2%s" format.ExtensionInUrl)

    files.[(sprintf "creflib2-class8.%s" format.Extension)]
    |> shouldContainText "Assembly"

    files.[(sprintf "creflib2-class8.%s" format.Extension)]
    |> shouldContainText "https://learn.microsoft.com/dotnet/api/system.reflection.assembly"

    // F# tests - tolerant resolution: unqualified type reference
    files.[(sprintf "creflib2-class9.%s" format.Extension)]
    |> shouldContainText "Class2"

    files.[(sprintf "creflib2-class9.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib2-class2%s" format.ExtensionInUrl)

    // F# tests - tolerant resolution: unqualified Type.Member reference
    files.[(sprintf "creflib2-class10.%s" format.Extension)]
    |> shouldContainText (
        sprintf "<a href=\"/reference/creflib2-class2%s#Other\">Class2.Other</a>" format.ExtensionInUrl
    )

    files.[(sprintf "creflib2-class10.%s" format.Extension)]
    |> shouldContainText (
        sprintf "and <a href=\"/reference/creflib2-class2%s#Method0\">Class2.Method0</a>" format.ExtensionInUrl
    )

    // F# tests - tolerant resolution: unqualified generic type reference
    files.[(sprintf "creflib2-class11.%s" format.Extension)]
    |> shouldContainText (sprintf "creflib2-genericclass2-1%s" format.ExtensionInUrl)

    files.[(sprintf "creflib2-class11.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "<a href=\"/reference/creflib2-genericclass2-1%s#Property\">GenericClass2.Property</a>"
            format.ExtensionInUrl
    )

[<Test>]
[<TestCaseSource("formats")>]
let ``Math in XML generated ok`` (format: OutputFormat) =
    let libraries = [ testBin </> "crefLib1.dll"; testBin </> "crefLib2.dll" ] |> fullpaths

    let output = getOutputDir format "crefLibs_math"
    printfn "Output: %s" output

    let inputs =
        [
            for lib in libraries ->
                ApiDocInput.FromFile(
                    lib,
                    sourceRepo = "https://github.com/fsprojects/FSharp.Formatting/tree/master",
                    sourceFolder = (__SOURCE_DIRECTORY__ </> "../.."),
                    mdcomments = false
                )
        ]

    let _model, _searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "CrefLibs",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = ([ testBin ] |> fullpaths)
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    // math is emitted ok
    files.[(sprintf "creflib2-mathtest.%s" format.Extension)]
    |> shouldContainText """This is XmlMath1 \(f(x)\)"""

    files.[(sprintf "creflib2-mathtest.%s" format.Extension)]
    |> shouldContainText
        """This is XmlMath2 \(\left\lceil \frac{\text{end} - \text{start}}{\text{step}} \right\rceil\)"""

    files.[(sprintf "creflib2-mathtest.%s" format.Extension)]
    |> shouldContainText """<p class='fsdocs-para'>XmlMath3</p>"""

    files.[(sprintf "creflib2-mathtest.%s" format.Extension)]
    |> shouldContainText """1 &lt; 2 &lt; 3 &gt; 0"""

[<Test>]
[<TestCaseSource("formats")>]
let ``See langword renders as inline code`` (format: OutputFormat) =
    let libraries = [ testBin </> "crefLib1.dll"; testBin </> "crefLib2.dll" ] |> fullpaths

    let output = getOutputDir format "crefLibs_langword"
    printfn "Output: %s" output

    let inputs =
        [
            for lib in libraries ->
                ApiDocInput.FromFile(
                    lib,
                    sourceRepo = "https://github.com/fsprojects/FSharp.Formatting/tree/master",
                    sourceFolder = (__SOURCE_DIRECTORY__ </> "../.."),
                    mdcomments = false
                )
        ]

    let _model, _searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "CrefLibs",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = ([ testBin ] |> fullpaths)
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    // a keyword has no cref to link, so it reads as code, the same as <c>true</c>
    files.[(sprintf "creflib2-class12.%s" format.Extension)]
    |> shouldContainText "Returns <code>true</code> when it works, otherwise <code>false</code>."

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs test that csharp (publiconly) support works`` (format: OutputFormat) =
    let libraries = [ testBin </> "csharpSupport.dll" ] |> fullpaths

    let output = getOutputDir format "csharpSupport"
    printfn "Output: %s" output

    let inputs =
        [
            for lib in libraries ->
                ApiDocInput.FromFile(
                    lib,
                    sourceRepo = "https://github.com/fsprojects/FSharp.Formatting/tree/master",
                    sourceFolder = (__SOURCE_DIRECTORY__ </> "../.."),
                    publicOnly = true,
                    mdcomments = false
                )
        ]

    let _model, _searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "CSharpSupport",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = ([ testBin ] |> fullpaths)
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    // C# tests

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Sample_Class"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Constructor"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Event"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Constructor"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Event"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Event"


    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Static_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Static_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Static_Event"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Sample_Class"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Method"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Property"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Event"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Static_Method"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Static_Property"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldNotContainText "My_Private_Static_Event"

//#if INTERACTIVE
//System.Diagnostics.Process.Start(output)
//#endif


[<Ignore "Ignored because publicOnly=false is currently not working, see https://github.com/fsprojects/FSharp.Formatting/pull/259">]
[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs test that csharp support works`` (format: OutputFormat) =
    let libraries = [ testBin </> "csharpSupport.dll" ] |> fullpaths

    let output = getOutputDir format "csharpSupport_private"

    printfn "Output: %s" output

    let inputs =
        [
            for lib in libraries ->
                ApiDocInput.FromFile(
                    lib,
                    sourceRepo = "https://github.com/fsprojects/FSharp.Formatting/tree/master",
                    sourceFolder = (__SOURCE_DIRECTORY__ </> "../.."),
                    publicOnly = false,
                    mdcomments = false
                )
        ]

    let _model, _searchIndex =
        DocsGenerator(format)
            .Run(
                inputs,
                output,
                collectionName = "CSharpSupport",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = ([ testBin ] |> fullpaths)
            )

    let fileNames = Directory.GetFiles(output </> "reference")

    let files = dict [ for f in fileNames -> Path.GetFileName(f), File.ReadAllText(f) ]

    // C# tests

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Sample_Class"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Constructor"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Event"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Constructor"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Event"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Event"


    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Static_Method"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Static_Property"

    files.[(sprintf "csharpsupport-sampleclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Static_Event"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Sample_Class"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Method"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Property"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Static_Event"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Static_Method"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Static_Property"

    files.[(sprintf "csharpsupport-samplestaticclass.%s" format.Extension)]
    |> shouldContainText "My_Private_Static_Event"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs process XML comments in two sample F# assemblies`` (format: OutputFormat) =
    let libraries = [ testBin </> "TestLib1.dll"; testBin </> "TestLib2.dll" ] |> fullpaths

    let files = generateApiDocs libraries format false "TestLibs"

    files.[(sprintf "fslib-class.%s" format.Extension)]
    |> shouldContainText "Readonly int property"

    files.[(sprintf "fslib-record.%s" format.Extension)]
    |> shouldContainText "This is name"

    files.[(sprintf "fslib-record.%s" format.Extension)]
    |> shouldContainText "Additional member"

    files.[(sprintf "fslib-union.%s" format.Extension)]
    |> shouldContainText "Hello of int"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "Sample class"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "Union sample"

    files.[(sprintf "fslib.%s" format.Extension)]
    |> shouldContainText "Record sample"

    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText "Somewhat nested type"

    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText "Somewhat nested module"

    files.[(sprintf "fslib-nested-nestedtype.%s" format.Extension)]
    |> shouldContainText "Very nested member"

    files.[(sprintf "fslib-nested-submodule.%s" format.Extension)]
    |> shouldContainText "Very nested field"


[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs highlights code snippets in Markdown comments`` (format: OutputFormat) =
    let library = testBin </> "TestLib1.dll" |> fullpath

    let files = generateApiDocs [ library ] format true "TestLib1"

    files.[(sprintf "fslib-myclass.%s" format.Extension)]
    |> shouldContainText """<span class="k">let</span>"""

    files.[(sprintf "fslib-myclass.%s" format.Extension)]
    |> shouldContainText """<span class="k">var</span>"""

    files.[(sprintf "fslib-myclass.%s" format.Extension)]
    |> withoutTags
    |> shouldContainText """val a: FsLib.MyClass"""

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs handles c# dlls`` (format: OutputFormat) =
    let library = testBin </> "FSharp.Formatting.CSharpFormat.dll" |> fullpath

    let files = (generateApiDocs [ library ] format false "CSharpFormat").Keys

    let optIndex = files |> Seq.tryFind (fun s -> s.EndsWith(sprintf "index.%s" format.Extension))

    optIndex.IsSome |> shouldEqual true

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs processes C# types and includes xml comments in docs`` (format: OutputFormat) =
    let library = __SOURCE_DIRECTORY__ </> "files" </> "CSharpFormat.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "CSharpFormat2"

    files.[(sprintf "manoli-utils-csharpformat.%s" format.Extension)]
    |> shouldContainText "CLikeFormat"

    files.[(sprintf "manoli-utils-csharpformat.%s" format.Extension)]
    |> shouldContainText "Provides a base class for formatting languages similar to C."

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs processes C# properties on types and includes xml comments in docs`` (format: OutputFormat) =
    let library = __SOURCE_DIRECTORY__ </> "files" </> "CSharpFormat.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "CSharpFormat3"

    files.[(sprintf "manoli-utils-csharpformat-clikeformat.%s" format.Extension)]
    |> shouldContainText "CommentRegEx"

    files.[(sprintf "manoli-utils-csharpformat-clikeformat.%s" format.Extension)]
    |> shouldContainText "Regular expression string to match single line and multi-line"

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs generates module link in nested types`` (format: OutputFormat) =

    let library = testBin </> "FsLib2.dll"

    let files = generateApiDocs [ library ] format false "FsLib2"

    let namespaceReference =
        match format with
        | Html -> """<a href="/reference/fslib.html">"""
        | Markdown -> "[FsLib](/reference/fslib)"

    // Check that the modules and type files have namespace information
    files.[(sprintf "fslib-class.%s" format.Extension)]
    |> shouldContainText "Namespace:"

    files.[(sprintf "fslib-class.%s" format.Extension)]
    |> shouldContainText namespaceReference

    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText "Namespace:"

    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText namespaceReference

    files.[(sprintf "fslib-nested-nestedtype.%s" format.Extension)]
    |> shouldContainText "Namespace:"

    files.[(sprintf "fslib-nested-nestedtype.%s" format.Extension)]
    |> shouldContainText namespaceReference

    files.[(sprintf "fslib-nested-submodule.%s" format.Extension)]
    |> shouldContainText "Namespace:"

    files.[(sprintf "fslib-nested-submodule.%s" format.Extension)]
    |> shouldContainText namespaceReference

    files.[(sprintf "fslib-nested-submodule-verynestedtype.%s" format.Extension)]
    |> shouldContainText "Namespace:"

    files.[(sprintf "fslib-nested-submodule-verynestedtype.%s" format.Extension)]
    |> shouldContainText namespaceReference

    // Check that the link to the module is correctly generated
    let parentModuleReference =
        match format with
        | Html -> """<a href="/reference/fslib-nested.html">"""
        | Markdown -> "[Nested](/reference/fslib-nested)"

    files.[(sprintf "fslib-nested-nestedtype.%s" format.Extension)]
    |> shouldContainText "Parent Module:"

    files.[(sprintf "fslib-nested-nestedtype.%s" format.Extension)]
    |> shouldContainText parentModuleReference

    // Only for nested types
    files.[(sprintf "fslib-class.%s" format.Extension)]
    |> shouldNotContainText "Parent Module:"

    // Check that the link to the module is correctly generated for types in nested modules
    let nestedParentModuleReference =
        match format with
        | Html -> """<a href="/reference/fslib-nested-submodule.html">"""
        | Markdown -> "[Submodule](/reference/fslib-nested-submodule)"

    files.[(sprintf "fslib-nested-submodule-verynestedtype.%s" format.Extension)]
    |> shouldContainText "Parent Module:"

    files.[(sprintf "fslib-nested-submodule-verynestedtype.%s" format.Extension)]
    |> shouldContainText nestedParentModuleReference

    // Check that nested submodules have links to its module
    files.[(sprintf "fslib-nested-submodule.%s" format.Extension)]
    |> shouldContainText "Parent Module:"

    files.[(sprintf "fslib-nested-submodule.%s" format.Extension)]
    |> shouldContainText parentModuleReference

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs omit works without markdown`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "FsLib2_omit"

    // Omitted items shouldn't have generated a file
    files.ContainsKey(sprintf "fslib-test_omit.%s" format.Extension)
    |> shouldEqual false

[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs test FsLib1`` (format: OutputFormat) =
    let library = testBin </> "FsLib1.dll" |> fullpath

    let files = generateApiDocs [ library ] format false "FsLib1_omit"

    files.ContainsKey(sprintf "fslib-test_omit.%s" format.Extension)
    |> shouldEqual false

[<Test>]
let ``ApiDocs test examples`` () =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] OutputFormat.Html false "FsLib2_examples"

    let testFile = sprintf "fslib-commentexamples.%s" OutputFormat.Html.Extension

    files.ContainsKey testFile |> shouldEqual true
    let content = files.[testFile]
    content.Contains "has-id" |> shouldEqual true

    // Check that the favicon href points to the root.
    let testFile = $"fslib.{OutputFormat.Html.Extension}"
    files.ContainsKey testFile |> shouldEqual true
    let content = files[testFile]
    content.Contains "href=\"/root/img/favicon.ico\"" |> shouldEqual true

// -------------------Markdown section-based layout----------------------------------
[<Test>]
let ``ApiDocs Markdown uses section-based member layout instead of tables`` () =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] OutputFormat.Markdown false "FsLib2_markdown_sections"

    let nestedContent = files.["fslib-nested.md"]

    // Each member should have an HTML anchor for backward-compatible links
    nestedContent |> shouldContainText """<a name="f"></a>"""

    // Each member should have a #### heading
    nestedContent |> shouldContainText "#### "

    // No markdown table header for members (the old layout had this)
    nestedContent |> shouldNotContainText "Function or value | Description | Source"

[<Test>]
let ``ApiDocs Markdown generates See also section for top-level seealso tags`` () =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] OutputFormat.Markdown false "FsLib2_markdown_seealso"

    let seeAlsoContent = files.["fslib-seealsoexamples.md"]

    seeAlsoContent |> shouldContainText "##### See also"
    seeAlsoContent |> shouldContainText "dothing"
    seeAlsoContent |> shouldContainText "dothing2"

[<Test>]
let ``ApiDocs HTML generates See also section for top-level seealso tags`` () =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] OutputFormat.Html false "FsLib2_html_seealso"

    let seeAlsoContent = files.["fslib-seealsoexamples.html"]

    seeAlsoContent |> shouldContainText "See also"
    seeAlsoContent |> shouldContainText "fsdocs-seealso-list"

[<Test>]
let ``ApiDocs Markdown generates Example and Note section headings`` () =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] OutputFormat.Markdown false "FsLib2_markdown_examples"

    let commentExamplesContent = files.["fslib-commentexamples.md"]

    // Examples should use ##### headings, not inline <br/>-separated text
    commentExamplesContent |> shouldContainText "##### Example"

    // Should not use the old <br/>-embedded example format
    commentExamplesContent |> shouldNotContainText "Example<br/>"

[<Test>]
let ``ApiDocs Markdown generates Parameters section for members with parameters`` () =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] OutputFormat.Markdown false "FsLib2_markdown_params"

    let issueContent = files.["fslib-test_issue472_t.md"]

    // Members with parameters should have a bold Parameters heading
    issueContent |> shouldContainText "**Parameters:**"

    // Each parameter should be listed individually, not embedded with <br/>
    issueContent |> shouldContainText "**arg1**"
    issueContent |> shouldContainText "**arg2**"

// -------------------Indirect links----------------------------------
[<Test>]
[<TestCaseSource("formats")>]
let ``ApiDocs generates cross-type links for Indirect Links`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] format true "FsLib2_indirect"

    // Check that a link to MyType exists when using Full Name of the type
    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "This function returns a <a href=\"/reference/fslib-nested-mytype%s\" title=\"MyType\">FsLib.Nested.MyType</a>"
            format.ExtensionInUrl
    )

    // Check that a link to OtherType exists when using Logical Name of the type only
    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "This function returns a <a href=\"/reference/fslib-nested-othertype%s\" title=\"OtherType\">OtherType</a>"
            format.ExtensionInUrl
    )

    // Check that a link to a module is created when using Logical Name only
    files.[(sprintf "fslib-duplicatedtypename.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "This type name will be duplicated in <a href=\"/reference/fslib-nested%s\" title=\"Nested\">Nested</a>"
            format.ExtensionInUrl
    )

    // Check that a link to a type with a duplicated name is created when using full name
    files.[(sprintf "fslib-nested-duplicatedtypename.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "This type has the same name as <a href=\"/reference/fslib-duplicatedtypename%s\" title=\"DuplicatedTypeName\">FsLib.DuplicatedTypeName</a>"
            format.ExtensionInUrl
    )

(*
  // Check that a link to a type with a duplicated name is created even when using Logical name only
  files.[(sprintf "fslib-nested.%s" format.Extension)] |> shouldContainText (sprintf "This function returns a <a href=\"/reference/fslib-duplicatedtypename%s\" title=\"DuplicatedTypeName\">DuplicatedTypeName</a> multiplied by 4."
  // Check that a link to a type with a duplicated name is not created when using Logical name only
  files.[(sprintf "fslib-nested.%s" format.Extension)] |> shouldContainText (sprintf "This function returns a [InexistentTypeName] multiplied by 5."
*)

// -------------------Inline code----------------------------------
[<Test>]
[<TestCaseSource("formats")>]
let ``Metadata generates cross-type links for Inline Code`` (format: OutputFormat) =
    let library = testBin </> "FsLib2.dll" |> fullpath

    let files = generateApiDocs [ library ] format true "FsLib2_inline"

    // Check that a link to MyType exists when using Full Name of the type in a inline code
    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "You will notice that <a href=\"/reference/fslib-nested-mytype%s\" title=\"MyType\"><code>FsLib.Nested.MyType</code></a> is just an <code>int</code>"
            format.ExtensionInUrl
    )

    // Check that a link to MyType exists when using Full Name of the type in a inline code
    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "You will notice that <a href=\"/reference/fslib-nested-othertype%s\" title=\"OtherType\"><code>OtherType</code></a> is just an <code>int</code>"
            format.ExtensionInUrl
    )

    // Check that a link to a type with a duplicated name is not created when using Logical name only
    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "<a href=\"/reference/fslib-duplicatedtypename%s\" title=\"DuplicatedTypeName\"><code>DuplicatedTypeName</code></a> is duplicated"
            format.ExtensionInUrl
    )

    // Check that a link to a type with a duplicated name is not created when using Logical name only
    files.[(sprintf "fslib-nested.%s" format.Extension)]
    |> shouldContainText "<code>InexistentTypeName</code> does not exists so it should no add a cross-type link"

    // Check that a link to a module is created when using Logical Name only
    files.[(sprintf "fslib-duplicatedtypename.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "This type name will be duplicated in <a href=\"/reference/fslib-nested%s\" title=\"Nested\"><code>Nested</code></a>"
            format.ExtensionInUrl
    )

    // Check that a link to a type with a duplicated name is created when using full name
    files.[(sprintf "fslib-nested-duplicatedtypename.%s" format.Extension)]
    |> shouldContainText (
        sprintf
            "This type has the same name as <a href=\"/reference/fslib-duplicatedtypename%s\" title=\"DuplicatedTypeName\"><code>FsLib.DuplicatedTypeName</code></a>"
            format.ExtensionInUrl
    )

[<Test>]
[<TestCaseSource("formats")>]
let ``Phased generation allows a custom menu template folder`` (format: OutputFormat) =
    let library = testBin </> "FsLib1.dll" |> fullpath
    let inputs = ApiDocInput.FromFile(library)
    let output = getOutputDir format "Phased"
    let templateFolder = DirectoryInfo(Directory.GetCurrentDirectory() </> "menu")
    templateFolder.Create()

    File.WriteAllText(
        templateFolder.FullName </> "_menu_template.html",
        """
HEADER: {{fsdocs-menu-header-content}}
HEADER ID: {{fsdocs-menu-header-id}}
ITEMS: {{fsdocs-menu-items}}
"""
    )

    File.WriteAllText(
        templateFolder.FullName </> "_menu-item_template.html",
        """
LINK: {{fsdocs-menu-item-link}}
LINK ID: {{fsdocs-menu-item-id}}
CONTENT: {{fsdocs-menu-item-content}}
ACTIVE: {{fsdocs-menu-item-active-class}}
"""
    )

    let phased =
        match format with
        | OutputFormat.Html ->
            ApiDocs.GenerateHtmlPhased([ inputs ], output, "Collection", [], menuTemplateFolder = "menu")
        | OutputFormat.Markdown ->
            ApiDocs.GenerateMarkdownPhased([ inputs ], output, "Collection", [], menuTemplateFolder = "menu")

    let substitutions = phased.GlobalSubstitutions

    let listOfNamespaces =
        substitutions
        |> Seq.choose (function
            | key, content ->
                if key = ParamKeys.``fsdocs-list-of-namespaces`` then
                    Some content
                else
                    None)
        |> Seq.head
        |> fun s ->
            s.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            |> Array.map (fun s -> s.Trim())
            |> String.concat "\n"

    // The global substitutions go on the content pages, which list the namespaces just as the API
    // pages do; nothing is marked active there, the reader is on a page of their own.
    Assert.AreEqual(
        $"""HEADER: API Reference
HEADER ID: api_reference
ITEMS:
LINK: /reference/fslib{format.ExtensionInUrl}
LINK ID: fslib
CONTENT: FsLib
ACTIVE:"""
            .Replace("\r", ""),
        listOfNamespaces
    )

[<Test>]
[<TestCaseSource("formats")>]
let ``The menu of the content pages lists the namespaces`` (format: OutputFormat) =
    let library = testBin </> "FsLib1.dll" |> fullpath
    let inputs = ApiDocInput.FromFile(library)
    let output = getOutputDir format "PhasedContentMenu"

    let phased =
        match format with
        | OutputFormat.Html -> ApiDocs.GenerateHtmlPhased([ inputs ], output, "Collection", [])
        | OutputFormat.Markdown -> ApiDocs.GenerateMarkdownPhased([ inputs ], output, "Collection", [])

    let listOfNamespaces =
        phased.GlobalSubstitutions
        |> Seq.pick (fun (key, content) ->
            if key = ParamKeys.``fsdocs-list-of-namespaces`` then
                Some content
            else
                None)

    // The content pages get the same list as the API pages, where they used to get a single link.
    listOfNamespaces
    |> shouldContainText (sprintf "reference/fslib%s" format.ExtensionInUrl)

    listOfNamespaces |> shouldContainText "API Reference"
    listOfNamespaces |> shouldNotContainText "All Namespaces"
    // The reader is on a content page, so no entry of this menu is the page they are on.
    listOfNamespaces |> shouldNotContainText "active"

[<Test>]
[<TestCaseSource("formats")>]
let ``The menu leaves out a namespace nested in another namespace`` (format: OutputFormat) =
    // Deedle documents 'Deedle' plus five namespaces inside it. Only the outermost one belongs in
    // the menu that every page carries; the API reference index stays the list of all of them.
    let library = root </> "files" </> "Deedle.dll"
    let inputs = ApiDocInput.FromFile(library, mdcomments = true)
    let output = getOutputDir format "PhasedNestedNamespaces"

    let phased =
        match format with
        | OutputFormat.Html -> ApiDocs.GenerateHtmlPhased([ inputs ], output, "Deedle", [], libDirs = [ testBin ])
        | OutputFormat.Markdown ->
            ApiDocs.GenerateMarkdownPhased([ inputs ], output, "Deedle", [], libDirs = [ testBin ])

    let listOfNamespaces =
        phased.GlobalSubstitutions
        |> Seq.pick (fun (key, content) ->
            if key = ParamKeys.``fsdocs-list-of-namespaces`` then
                Some content
            else
                None)

    listOfNamespaces
    |> shouldContainText (sprintf "reference/deedle%s" format.ExtensionInUrl)

    for nested in [ "deedle-indices"; "deedle-indices-linear"; "deedle-internal"; "deedle-keys"; "deedle-vectors" ] do
        listOfNamespaces |> shouldNotContainText nested

[<Test>]
[<TestCaseSource("formats")>]
let ``A namespace page lists the namespaces nested in it`` (format: OutputFormat) =
    // The counterpart of the menu folding them away: the page of the outermost namespace is where
    // the reader finds the ones it stands for.
    let library = root </> "files" </> "Deedle.dll"
    let input = ApiDocInput.FromFile(library, mdcomments = true)
    let output = getOutputDir format "NestedNamespacePage"

    let _model, _index =
        DocsGenerator(format)
            .Run(
                [ input ],
                output,
                collectionName = "Deedle",
                template = docTemplate format,
                substitutions = substitutions,
                libDirs = [ testBin ]
            )

    let deedlePage = File.ReadAllText(output </> "reference" </> sprintf "deedle.%s" format.Extension)

    deedlePage |> shouldContainText "Deedle.Vectors"
    deedlePage |> shouldContainText "Deedle.Vectors.ArrayVector"
    deedlePage |> shouldContainText "Deedle.Indices"
    deedlePage |> shouldContainText "Deedle.Internal"
    deedlePage |> shouldContainText "Deedle.Keys"

    deedlePage
    |> shouldContainText (sprintf "deedle-vectors%s" format.ExtensionInUrl)

[<Test>]
let ``ApiDocs includes type whose name matches its namespace (issue 944)`` () =
    // Regression test: a type named 'SameNameLib.SameNameLib' was previously missing
    // from the generated API docs when the type name equalled the namespace name.
    let library = testBin </> "SameNameLib.dll"
    let inputs = [ ApiDocInput.FromFile(library) ]

    let model =
        ApiDocs.GenerateModel(
            inputs,
            collectionName = "SameNameLib",
            substitutions = substitutions,
            libDirs = [ testBin ]
        )

    let ns = model.Collection.Namespaces |> List.tryFind (fun n -> n.Name = "SameNameLib")
    ns |> Option.isSome |> shouldEqual true

    let entities = ns.Value.Entities

    let typeEntity = entities |> List.tryFind (fun e -> e.IsTypeDefinition && e.Name = "SameNameLib")

    typeEntity |> Option.isSome |> shouldEqual true

    let typeUrl = typeEntity.Value.UrlBaseName

    // URL base name must NOT be empty; it distinguishes the type page from the namespace page
    typeUrl |> shouldNotEqual ""

let runtest testfn =
    try
        testfn ()
    with e ->
        printfn "Error -\n%s\n\nStackTrace -\n%s\n\n\TargetSite -\n%s\n" e.Message e.StackTrace e.TargetSite.Name
#if INTERACTIVE
printfn "Metadata generates cross-type links for Inline Code"
runtest ``Metadata generates cross-type links for Inline Code``

printfn "Metadata generates cross-type links for Indirect Links"
runtest ``Metadata generates cross-type links for Indirect Links``

printfn "ApiDocs test FsLib1"
runtest ``ApiDocs test FsLib1``

printfn "ApiDocs omit works without markdown"
runtest ``ApiDocs omit works without markdown``

printfn "ApiDocs generates module link in nested types"
runtest ``ApiDocs generates module link in nested types``
runtest ``ApiDocs processes C# properties on types and includes xml comments in docs``

printfn "ApiDocs handles c# dlls"
runtest ``ApiDocs handles c# dlls``

printfn "ApiDocs highlights code snippets in Markdown comments"
runtest ``ApiDocs highlights code snippets in Markdown comments``

printfn "ApiDocs process XML comments in two sample F# assemblies"
runtest ``ApiDocs process XML comments in two sample F# assemblies``

printfn "ApiDocs works on sample Deedle assembly"
runtest ``ApiDocs works on sample Deedle assembly``

printfn "ApiDocs works on two sample F# assemblies"
runtest ``ApiDocs works on two sample F# assemblies``

printfn "ApiDocs test that csharp (publiconly) support works"
runtest ``ApiDocs test that csharp (publiconly) support works``

printfn "ApiDocs test that cref generation works"
runtest ``ApiDocs test that cref generation works``

#endif
