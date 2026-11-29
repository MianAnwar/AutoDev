extern alias sandboxd;

using System.Text;
using sandboxd::AutoDev.Sandbox.Daemon.Execution;
using Proto = sandboxd::AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Tests.Daemon;

/// <summary>Parsed test results from TRX, with failures classified for ConfirmRepro (spec Section 5.3).</summary>
public sealed class TrxParserTests
{
    private const string Trx = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun id="1" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testName="App.Tests.CalculatorTests.Adds" outcome="Passed" />
            <UnitTestResult testName="App.Tests.ReproTests.RoundsHalfUp" outcome="Failed">
              <Output><ErrorInfo><Message>Assert.Equal() Failure: Values differ
        Expected: 3
        Actual:   2</Message><StackTrace>   at App.Tests.ReproTests.RoundsHalfUp() in /workspace/tests/ReproTests.cs:line 9</StackTrace></ErrorInfo></Output>
            </UnitTestResult>
            <UnitTestResult testName="App.Tests.ReproTests.Throws" outcome="Failed">
              <Output><ErrorInfo><Message>System.NullReferenceException : Object reference not set to an instance of an object.</Message><StackTrace>   at App.Parser.Parse()</StackTrace></ErrorInfo></Output>
            </UnitTestResult>
            <UnitTestResult testName="App.Tests.SlowTests.Hangs" outcome="Timeout" />
            <UnitTestResult testName="App.Tests.SkipTests.Skipped" outcome="NotExecuted" />
          </Results>
        </TestRun>
        """;

    [Fact]
    public void CountsAndClassifiesFailures()
    {
        TestRunSummary summary = TrxParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(Trx)));
        Assert.Equal(5, summary.Total);
        Assert.Equal(1, summary.Passed);
        Assert.Equal(3, summary.Failed);
        Assert.Equal(1, summary.Skipped);
        Assert.Equal(Proto.TestFailureKind.Assertion, summary.Failures.Single(f => f.Name.EndsWith("RoundsHalfUp", StringComparison.Ordinal)).FailureKind);
        Assert.Equal(Proto.TestFailureKind.Exception, summary.Failures.Single(f => f.Name.EndsWith("Throws", StringComparison.Ordinal)).FailureKind);
        Assert.Equal(Proto.TestFailureKind.Timeout, summary.Failures.Single(f => f.Name.EndsWith("Hangs", StringComparison.Ordinal)).FailureKind);
        Assert.StartsWith("Assert.Equal() Failure", summary.Failures[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DtdsAreRefused()
    {
        const string hostile = """<?xml version="1.0"?><!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/passwd">]><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">&e;</TestRun>""";
        Assert.ThrowsAny<System.Xml.XmlException>(() => TrxParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(hostile))));
    }
}
