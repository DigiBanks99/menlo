namespace Menlo.AppHost;

internal static class WaitExtensions
{
    /// <summary>
    /// Starts a resource only once another one has finished, when there is another one.
    /// </summary>
    public static IResourceBuilder<T> WaitForCompletionOf<T>(this IResourceBuilder<T> builder, IResourceBuilder<IResource>? other)
        where T : IResourceWithWaitSupport =>
        other is null ? builder : builder.WaitForCompletion(other);
}
