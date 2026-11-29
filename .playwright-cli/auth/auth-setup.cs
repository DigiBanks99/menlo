using System.Diagnostics;
using System.Text.RegularExpressions;

const string playwrightCli = "playwright-cli.cmd";
const string session = "-s=ms-auth";
const string authFile = ".auth.json";

Console.WriteLine("Starting authentication setup...");
using Process openProcess = Process.Start(new ProcessStartInfo
{
    FileName = playwrightCli,
    ArgumentList = { "open", "https://localhost:7298/sign-in?returnUrl=%2F", "--headed", session },
    UseShellExecute = false,
    RedirectStandardOutput = false,
    RedirectStandardError = false
})!;
await openProcess.WaitForExitAsync();

Console.WriteLine("Waiting for the 'Sign in with Microsoft' button to appear...");
ProcessTextOutput refText = await Process.RunAndCaptureTextAsync(playwrightCli, [session, "find", "Sign in with Microsoft"]);
Match buttonRef = Regex.Match(
    refText.StandardOutput,
    @"Sign in with Microsoft[^\r\n]*\[ref=(?<ref>[^\]]+)\]",
    RegexOptions.IgnoreCase);
if (!buttonRef.Success)
{
    throw new Exception("Could not find the 'Sign in with Microsoft' button.");
}

Console.WriteLine($"Clicking the 'Sign in with Microsoft' button [ref={buttonRef.Groups["ref"].Value}]");
ProcessTextOutput clickText = await Process.RunAndCaptureTextAsync(playwrightCli, [session, "click", buttonRef.Groups["ref"].Value]);
Console.WriteLine(clickText.StandardOutput);

// Pause so you can complete Microsoft login + MFA in the headed browser
Console.WriteLine("Complete the Microsoft sign-in in the browser window.");
Console.WriteLine("Once redirected back to your app, press ENTER here to save .auth.json...");
Console.ReadLine();

// Save cookies and localStorage to .auth.json
Console.WriteLine($"Saving storage state to {authFile}...");
ProcessTextOutput saveText = await Process.RunAndCaptureTextAsync(playwrightCli, [session, "state-save", authFile]);
Console.WriteLine(saveText.StandardOutput);
if (!string.IsNullOrWhiteSpace(saveText.StandardError))
{
    Console.Error.WriteLine(saveText.StandardError);
}

// Close the session cleanly
await Process.RunAndCaptureTextAsync(playwrightCli, [session, "close"]);
Console.WriteLine("Done!");
