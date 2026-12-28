namespace FsLib

open System

/// An attribute that takes a type
[<AttributeUsage(AttributeTargets.Class)>]
type BuiltByAttribute(builder: Type, methodName: string) =
    inherit Attribute()
    member _.Builder = builder
    member _.MethodName = methodName

/// Creates values for another type
[<AbstractClass; Sealed>]
type PageLinksBuilder<'T> =
    /// Creates a value
    static member Create(value: 'T) = value

/// A type with a type as an attribute argument
// FSharp.Compiler.Service cannot read a typedefof<_> argument, it throws
[<BuiltBy(typedefof<PageLinksBuilder<_>>, "Create")>]
type WithTypeArgument() =
    /// The only member
    member _.Value = 1

/// <summary>A type without a page</summary>
/// <exclude/>
type TypeWithoutPage() =
    /// <summary>A member without a page</summary>
    member _.Value = 1

[<CompilerMessage("Hidden from the docs", 9998, IsHidden = true)>]
type CompilerHiddenType() =
    member _.Value = 1

#nowarn "9998"

/// <summary>A module without a page. What is nested in it does have one.</summary>
/// <exclude/>
module ExcludedModule =
    /// <summary>A type in an excluded module</summary>
    type InExcludedModule() =
        member _.Value = 1

    /// <summary>A module in an excluded module</summary>
    module Deep =
        /// <summary>A type further down</summary>
        type InDeep() =
            member _.Value = 1

    /// <summary>An excluded module in an excluded module: nothing in it has a page</summary>
    /// <exclude/>
    module Buried =
        /// <summary>A type without a page</summary>
        type Unreachable() =
            member _.Value = 1

/// <summary>An exception without a page</summary>
/// <exclude/>
type HiddenException() =
    inherit Exception()

/// <summary>A hidden base class with overloads</summary>
[<CompilerMessage("Hidden from the docs", 9998, IsHidden = true)>]
type HiddenBase() =
    /// <summary>Adds a number</summary>
    member _.Add(value: int) = value

    /// <summary>Adds a text</summary>
    member _.Add(value: string) = value

/// <summary>A type that inherits overloads from a type without a page</summary>
type VisibleDerived() =
    inherit HiddenBase()
    /// <summary>A member of its own</summary>
    member _.Own = 1

/// <summary>A type with a reference to <see cref="!:MissingInline"/></summary>
/// <seealso cref="!:MissingSeeAlso"/>
type UnresolvedReferences() =
    /// <summary>Throws something the compiler could not find</summary>
    /// <exception cref="!:MissingException">Thrown when missing</exception>
    member _.Throws() = 1

/// <summary>A type that mentions <see cref="T:FsLib.TypeWithoutPage"/></summary>
/// <seealso cref="T:FsLib.TypeWithoutPage"/>
type MentionsTypeWithoutPage() =
    /// <summary>Returns the type without a page</summary>
    member _.Excluded() = TypeWithoutPage()

    /// <summary>Returns the hidden type</summary>
    member _.Hidden() = CompilerHiddenType()

    /// <summary>Links to <see cref="T:FsLib.ExcludedModule.Deep.InDeep"/></summary>
    /// <exception cref="T:FsLib.HiddenException">Thrown when hidden</exception>
    /// <seealso cref="T:FsLib.HiddenException"/>
    member _.Nested() = ExcludedModule.InExcludedModule()

    /// <summary>Returns a type that is out of reach</summary>
    member _.Buried() = ExcludedModule.Buried.Unreachable()

    /// <summary>Returns a type with a page</summary>
    member _.Visible() = WithTypeArgument()

    /// <summary>A member the page leaves out</summary>
    /// <exclude/>
    member _.LeftOut() = 1

    /// <summary>A member the page leaves out as well</summary>
    [<Obsolete("Use Visible")>]
    member _.Outdated() = 1

/// <summary>Two examples with their own tool tips</summary>
module TwoExamples =
    /// <summary>The first function</summary>
    /// <example>
    /// <code lang="fsharp">
    /// let firstExample = 1
    /// </code>
    /// </example>
    let first () = 1

    /// <summary>The second function</summary>
    /// <example>
    /// <code lang="fsharp">
    /// let secondExample = "two"
    /// </code>
    /// </example>
    let second () = 2

    /// <summary>A function with code in the docs of its parameter and result</summary>
    /// <param name="x"><code lang="fsharp">let paramSample = 1</code></param>
    /// <returns><code lang="fsharp">let returnSample = 2</code></returns>
    let documented (x: int) = x
