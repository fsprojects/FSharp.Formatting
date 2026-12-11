namespace FsLib

/// <summary>
/// Sample type with overloaded methods and constructors, used to test overload grouping (issue #585).
/// </summary>
type OverloadedCalculator() =

    /// <summary>
    /// Secondary constructor taking an initial value.
    /// </summary>
    /// <param name="initial">The initial value.</param>
    new(initial: int) = OverloadedCalculator()

    /// <summary>
    /// Adds two integers.
    /// </summary>
    /// <param name="x">The first integer.</param>
    /// <param name="y">The second integer.</param>
    /// <returns>The sum of the two integers.</returns>
    member _.Add(x: int, y: int) = x + y

    /// <summary>
    /// Adds three integers.
    /// </summary>
    /// <param name="x">The first integer.</param>
    /// <param name="y">The second integer.</param>
    /// <param name="z">The third integer.</param>
    /// <returns>The sum of the three integers.</returns>
    member _.Add(x: int, y: int, z: int) = x + y + z

    /// <summary>
    /// Creates a calculator from a single name.
    /// </summary>
    /// <param name="name">The calculator name.</param>
    /// <returns>A new calculator.</returns>
    static member Create(name: string) = OverloadedCalculator()

    /// <summary>
    /// Creates a calculator from a name and a repeat count.
    /// </summary>
    /// <param name="name">The calculator name.</param>
    /// <param name="repeat">How many times to repeat the name.</param>
    /// <returns>A new calculator.</returns>
    static member Create(name: string, repeat: int) = OverloadedCalculator()

    /// <summary>
    /// A non-overloaded member, which should not be grouped.
    /// </summary>
    /// <param name="x">The input value.</param>
    /// <returns>The input value unchanged.</returns>
    member _.Single(x: int) = x
