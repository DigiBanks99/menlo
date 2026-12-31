using Menlo.Lib.Purchases.Entities;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.Entities;

public sealed class TextVectorTests
{
    // Longer than a multiple of what a processor adds up at once
    private const int Size = 768 + 3;

    [Test]
    public void OnlyTheDirectionCounts()
    {
        TextVector one = Of(index => index % 7);

        one.SimilarityTo(Of(index => index % 7 * 5)).ShouldBe(1, 1e-5);
        one.SimilarityTo(Of(index => -(index % 7))).ShouldBe(0);
        Of(index => index == Size - 1 ? 1 : 0).SimilarityTo(Of(index => index >= Size - 2 ? 1 : 0)).ShouldBe(Math.Sqrt(0.5), 1e-5);
    }

    [Test]
    public void ATextWithoutADirectionIsLikeNoOther() => Of(_ => 0).SimilarityTo(Of(_ => 1)).ShouldBe(0);

    [Test]
    public void VectorsOfDifferentModelsAreRefused() =>
        Should.Throw<ArgumentException>(() => Of(_ => 1).SimilarityTo(TextVector.Of("text", "small", [1f, 0f])));

    private static TextVector Of(Func<int, float> number) => TextVector.Of("text", "model", [.. Enumerable.Range(0, Size).Select(number)]);
}
