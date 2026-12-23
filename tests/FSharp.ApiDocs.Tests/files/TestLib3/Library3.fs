namespace FsLib

module PartiallyDocumented =

    /// Should be omitted (but will generated a warning)
    /// [omit]
    let shouldBeOmitted () = ()

    /// <exclude/>
    /// <summary>
    /// Should be excluded
    /// </summary>
    let shouldBeExcluded1 () = ()

    /// <summary>
    /// Should be excluded
    /// </summary>
    /// <exclude/>
    let shouldBeExcluded2 () = ()

    // Should be excluded
    /// <exclude/>
    let shouldBeExcluded3 () = ()

    /// <exclude/>
    // Should be excluded
    let shouldBeExcluded4 () = ()

    /// <exclude/>
    let shouldBeExcluded5 () = ()

    /// <exclude/>
    /// This triple-'/' comment auto-creates a summary element with the exclude tag escaped into its text
    let shouldBeExcluded6 () = ()

    /// This triple-'/' comment auto-creates a summary element with the exclude tag escaped into its text
    /// <exclude/>
    let shouldBeExcluded7 () = ()

    /// <summary>
    /// Returns unit
    /// </summary>
    let returnUnit () = ()

    /// <summary>
    /// Should be excluded
    /// </summary>
    /// <exclude/>
    module NotDocumented1 =
        let a = 10

    /// <exclude/>
    module NotDocumented2 =
        let a = 10

    /// This triple-'/' comment auto-creates a summary element with the exclude tag escaped into its text
    /// <exclude/>
    module NotDocumented3 =
        let a = 10

    [<CompilerMessage("Internal helper, hidden from IntelliSense", 9999, IsHidden = true)>]
    let shouldBeExcludedCompilerHidden x = x

    let x = 10

/// Members whose parameters have no names
type IUnnamedParameters =
    abstract Tupled: int * string * bool -> unit
    abstract Curried: int * string -> bool -> unit

/// Members whose usage text has a short and a long parameter list
type UsageParameters() =
    /// Takes an index
    member _.Item
        with get (index: int) = index

    /// Takes a short parameter list
    member _.Short(?count: int) = defaultArg count 0

    /// Takes a long parameter list
    member _.Long
        (
            ?aVeryLongParameterName1: int,
            ?aVeryLongParameterName2: int,
            ?aVeryLongParameterName3: int,
            ?aVeryLongParameterName4: int
        ) =
        [ aVeryLongParameterName1; aVeryLongParameterName2; aVeryLongParameterName3; aVeryLongParameterName4 ]

/// A builder with a custom operation, which has another name than its method
type UsageBuilder() =
    member _.Yield(x: 'T) = [ x ]

    /// Keeps the items the predicate holds for
    [<CustomOperation("keepWhere")>]
    member _.KeepItems(source: int list, predicate: int -> bool) = List.filter predicate source

/// A case with nothing to show in a tool tip, and one with a field
type UsageCases =
    | WithoutFields
    | WithField of size: int
