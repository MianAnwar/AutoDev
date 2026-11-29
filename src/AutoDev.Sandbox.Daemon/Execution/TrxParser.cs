using System.Xml;
using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Daemon.Execution;

/// <summary>Aggregated results of one or more TRX files.</summary>
public sealed record TestRunSummary(int Total, int Passed, int Failed, int Skipped, IReadOnlyList<TestCaseResult> Failures)
{
    /// <summary>No results.</summary>
    public static readonly TestRunSummary Empty = new(0, 0, 0, 0, []);

    /// <summary>Adds <paramref name="other"/>, keeping at most <see cref="TrxParser.MaxFailures"/> failures.</summary>
    public TestRunSummary Add(TestRunSummary other) => new(
        Total + other.Total, Passed + other.Passed, Failed + other.Failed, Skipped + other.Skipped,
        Failures.Concat(other.Failures).Take(TrxParser.MaxFailures).ToList());
}

/// <summary>
/// Parses VSTest TRX files into <c>RunTestsReply</c> counts and failures (spec Section 5.3: "parsed log, never the whole
/// TRX"). The file was written by code running in the sandbox, so it is read with DTDs and external entities off and a
/// size cap. Failures are classified so <c>ConfirmRepro</c> can require "failed by assertion".
/// </summary>
public static class TrxParser
{
    /// <summary>At most this many failures are returned.</summary>
    public const int MaxFailures = 50;

    /// <summary>Each failure message is capped to this many characters.</summary>
    public const int MaxMessageChars = 2000;

    private const string Namespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    // Markers of an assertion failure in the message or stack trace (xUnit, NUnit, MSTest, Shouldly, FluentAssertions).
    private static readonly string[] AssertionMarkers =
        ["Xunit.Assert", "Xunit.Sdk.", "Assert.", "AssertFailedException", "AssertionException", "NUnit.Framework.Assert",
         "Shouldly.", "FluentAssertions.", "AwesomeAssertions."];

    /// <summary>Parses one TRX stream.</summary>
    public static TestRunSummary Parse(Stream trx)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 64L * 1024 * 1024,
            IgnoreWhitespace = true,
        };
        int total = 0, passed = 0, failed = 0, skipped = 0;
        var failures = new List<TestCaseResult>();
        using XmlReader reader = XmlReader.Create(trx, settings);
        while (reader.ReadToFollowing("UnitTestResult", Namespace))
        {
            string name = reader.GetAttribute("testName") ?? "";
            string outcome = reader.GetAttribute("outcome") ?? "";
            total++;
            switch (outcome)
            {
                case "Passed":
                    passed++;
                    break;
                case "Failed" or "Error" or "Timeout" or "Aborted":
                    failed++;
                    (string message, string stack) = ReadErrorInfo(reader);
                    if (failures.Count < MaxFailures)
                        failures.Add(new TestCaseResult { Name = name, Passed = false, FailureKind = Classify(outcome, message, stack), Message = Cap(message) });
                    break;
                default:
                    skipped++;
                    break;
            }
        }
        return new TestRunSummary(total, passed, failed, skipped, failures);
    }

    /// <summary>Assertion, timeout or exception, from the TRX outcome and error text.</summary>
    public static TestFailureKind Classify(string outcome, string message, string stackTrace)
    {
        if (outcome == "Timeout") return TestFailureKind.Timeout;
        bool assertion = AssertionMarkers.Any(m => message.Contains(m, StringComparison.Ordinal) || stackTrace.Contains(m, StringComparison.Ordinal));
        return assertion ? TestFailureKind.Assertion : TestFailureKind.Exception;
    }

    private static (string Message, string Stack) ReadErrorInfo(XmlReader reader)
    {
        string message = "", stack = "";
        if (reader.IsEmptyElement) return (message, stack);
        using XmlReader result = reader.ReadSubtree();
        result.Read();
        while (!result.EOF)
        {
            bool isText = result.NodeType == XmlNodeType.Element && result.NamespaceURI == Namespace && result.LocalName is "Message" or "StackTrace";
            if (!isText)
            {
                result.Read();
                continue;
            }
            // ReadElementContentAsString already advances to the next sibling.
            if (result.LocalName == "Message") message = result.ReadElementContentAsString();
            else stack = result.ReadElementContentAsString();
        }
        return (message, stack);
    }

    private static string Cap(string message) => message.Length > MaxMessageChars ? message[..MaxMessageChars] : message;
}
