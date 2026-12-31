using System.Numerics;
using System.Runtime.InteropServices;

namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// What a model makes of a text: a direction in space. Texts with nearly the same meaning have nearly the same direction.
/// </summary>
public sealed class TextVector
{
    private readonly byte[] _numbers;

    private TextVector(string text, string model, byte[] numbers)
    {
        Text = text;
        Model = model;
        _numbers = numbers;
    }

    /// <summary>Gets the text as the model got it (see <see cref="ValueObjects.EmbeddedText"/>).</summary>
    public string Text { get; }

    /// <summary>Gets the name of the model that made it. Vectors of two models can't be compared.</summary>
    public string Model { get; }

    /// <summary>Gets the numbers. Together they have a length of 1.</summary>
    public ReadOnlySpan<float> Numbers => MemoryMarshal.Cast<byte, float>(_numbers);

    /// <summary>
    /// Keeps the vector of a text.
    /// </summary>
    /// <param name="text">The text as the model got it.</param>
    /// <param name="model">The name of the model.</param>
    /// <param name="numbers">What the model answered, at any length.</param>
    public static TextVector Of(string text, string model, ReadOnlySpan<float> numbers)
    {
        double length = 0;
        foreach (float number in numbers)
        {
            length += (double)number * number;
        }

        length = Math.Sqrt(length);
        float[] unit = new float[numbers.Length];
        for (int index = 0; index < unit.Length && length > 0; index++)
        {
            unit[index] = (float)(numbers[index] / length);
        }

        return new TextVector(text, model, MemoryMarshal.AsBytes(unit).ToArray());
    }

    /// <summary>
    /// How alike the meaning of two texts is, from 0 to 1.
    /// </summary>
    /// <param name="other">A vector of the same model.</param>
    public double SimilarityTo(TextVector other)
    {
        ReadOnlySpan<float> one = Numbers;
        ReadOnlySpan<float> two = other.Numbers;
        if (one.Length != two.Length)
        {
            throw new ArgumentException($"A vector of {two.Length} numbers can't be compared with one of {one.Length}.", nameof(other));
        }

        ReadOnlySpan<Vector<float>> ones = MemoryMarshal.Cast<float, Vector<float>>(one);
        ReadOnlySpan<Vector<float>> twos = MemoryMarshal.Cast<float, Vector<float>>(two);
        Vector<float> sums = Vector<float>.Zero;
        for (int index = 0; index < ones.Length; index++)
        {
            sums += ones[index] * twos[index];
        }

        float sum = Vector.Sum(sums);
        for (int index = ones.Length * Vector<float>.Count; index < one.Length; index++)
        {
            sum += one[index] * two[index];
        }

        return Math.Clamp(sum, 0, 1);
    }
}
