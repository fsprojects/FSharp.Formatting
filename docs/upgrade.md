---
category: Advanced
categoryindex: 3
index: 1
---

# Upgrading fsdocs

## From version 22 to 23

Update the tool:

    [lang=text]
    dotnet tool update fsdocs-tool --prerelease

For most sites, that is all. There is more to do if you have:

- [your own `_template.html`](#Your-own-template)
- [your own menu templates](#Your-own-menu-templates)
- [CSS or JavaScript that targets code snippets](#Your-own-CSS-or-JavaScript)
- [a build script that passes options to `fsdocs`](#Your-build-script)
- [code that calls the `FSharp.Formatting` packages](#Your-own-generator)

### Your own template

`{{root}}` is now a relative path, such as `./` or `../`, so a site works wherever you host it. Your links to pages,
stylesheets and images keep working. Social media metadata needs the full URL of the site, which is now
`{{fsdocs-site-root}}`. Change these two tags in `_template.html`:

| Tag            | New `content`                                            |
|:---------------|:---------------------------------------------------------|
| `og:url`       | `{{fsdocs-site-root}}{{fsdocs-source-basename}}.html`    |
| `twitter:site` | `{{fsdocs-site-root}}`                                   |

Version 23 also adds [keyboard navigation](commandline.html#Keyboard-navigation). To get it, add this line below the other
scripts:

`<script type="module" src="{{root}}content/fsdocs-hotkeys.js"></script>`

### Your own menu templates

The API Reference section of the menu now lists your namespaces on every page. Before, the content pages only had an
"All Namespaces" link there. If you miss that link,
[the styling guide](styling.html#Customizing-menu-items-by-template) shows how to add it back.

### Your own CSS or JavaScript

Code snippets are no longer HTML tables, so these selectors stop matching:

| Replace                            | With                      |
|:-----------------------------------|:--------------------------|
| `table.pre`, `.code-block-wrapper` | `.fsdocs-snippet`         |
| `td.lines`                         | `.fsdocs-snippet-lines`   |
| `td.snippet`                       | `.fsdocs-snippet .fssnip` |

The default syntax colors are new. If you override some of the `--code-*` variables, check that your colors still go well
with the rest.

If you wrote your own search script, put the value of `data-root` on the `<html>` element in front of each `uri` from
`index.json`. Those are relative now too.

### Your build script

- Replace `--parameters root <url>` with `--parameters fsdocs-site-root <url>`.
- Replace `fsdocs watch --root <url>` with `fsdocs watch --site-root <url>`.
- Replace `fsdocs watch --noserver` with `fsdocs build`.
- If you read files from `tmp/watch`, run `fsdocs build` and read them from `output`. `fsdocs watch` builds pages in memory
  and no longer writes them to disk.

### Your own generator

- `Menu.createMenu` takes the substitutions of the page as its second argument.
- `Menu.MenuItem` has a new `Title` field. Set it to `None` if you don't need hover text.
- `PageContentList.mkPageContentMenu` also returns the HTML of the page, with markers the menu needs. Render that HTML
  instead of your original.
- `ToolTipSpan` has a new `Token` case to handle in your pattern matches.
- `ApiDocMemberDetails` has a new `usageName` field after `usageHtml`. Add it where you create or match on this type.
- Log messages are off by default. Call `Logging.UseConsole` to see them.

### What your readers will notice

Overloads of a method now share one entry, which links to a page with all of them. Links such as `#Add` still work. The
numbered ones, such as `#Add-2`, can point to a different overload after you add one, so don't share those.

The [release notes](https://github.com/fsprojects/FSharp.Formatting/blob/main/RELEASE_NOTES.md) list everything else.

## From ProjectScaffold

Here are the typical steps to upgrade a repo based on `ProjectScaffold` to use `fsdocs`

1. Run

       [lang=text]
       dotnet new tool
       dotnet tool install fsdocs-tool

2. Delete all of `docs\tools` particularly `docs\tool\generate.fsx`.  Keep a copy of any templates for reference as you'll have to copy some bits across to the new template.

3. Put your docs directory so it reflects the final shape of the site. For example move the content of `docs\input\*` and `docs\files\*` directly to `docs\*`

4. Follow the notes in [styling](styling.html) to start to style your site.

5. Run

       [lang=text]
       dotnet fsdocs watch

   and edit and test your docs.

6. If using FAKE adjust `build.fsx` e.g.

       [lang=text]
       Target.create "GenerateDocs" (fun _ ->
          Shell.cleanDir ".fsdocs"
          DotNet.exec id "fsdocs" "build --clean" |> ignore
       )
       
       Target.create "ReleaseDocs" (fun _ ->
           Git.Repository.clone "" projectRepo "temp/gh-pages"
           Git.Branches.checkoutBranch "temp/gh-pages" "gh-pages"
           Shell.copyRecursive "output" "temp/gh-pages" true |> printfn "%A"
           Git.CommandHelper.runSimpleGitCommand "temp/gh-pages" "add ." |> printfn "%s"
           let cmd = sprintf """commit -a -m "Update generated documentation for version %s""" release.NugetVersion
           Git.CommandHelper.runSimpleGitCommand "temp/gh-pages" cmd |> printfn "%s"
           Git.Branches.push "temp/gh-pages"
       )

7. Consider creating `docs\_template.fsx` and `docs\_template.ipynb` to enable co-generation of F# scripts and F# notebooks.

   Add load sections to make sure your notebooks and scripts contain the right content to load packages out of repo.  For example [like this](https://github.com/fsprojects/FSharp.Formatting/blob/master/docs/literate.fsx#L1).

Sample commands: 

    [lang=text]
    dotnet tool install fsdocs-tool --local
    git add dotnet-tools.json   
    git rm -fr docs/tools
    git mv docs/input/* docs
    git mv docs/files/* docs
    
    <manually download and fixup the _template.html>

    dotnet fsdocs watch

    touch docs/_template.fsx
    touch docs/_template.ipynb
    git add docs/_template.fsx
    git add docs/_template.ipynb

Here is an example PR: https://github.com/fsprojects/FSharp.Control.AsyncSeq/pull/116

