using Microsoft.Extensions.Logging;

namespace Menlo.AI.Services;

public static partial class LoggerMessages
{
    [LoggerMessage(LogLevel.Debug, "Receipt read from {photoCount} photos and produced {replyLength} characters: {reply}")]
    public static partial void ReceiptRead(this ILogger logger, int photoCount, int replyLength, string reply);

    [LoggerMessage(LogLevel.Debug, "Vision service call started with {imageCount} images of type {mediaType} and prompt: {prompt}")]
    public static partial void VisionServiceCallStarted(this ILogger logger, int imageCount, string mediaType, string prompt);

    [LoggerMessage(LogLevel.Debug, "Vision service call completed with {imageCount} images of type {mediaType} and prompt: {prompt}. Response length: {responseLength}")]
    public static partial void VisionServiceCallCompleted(this ILogger logger, int imageCount, string mediaType, string prompt, string responseLength);
}
