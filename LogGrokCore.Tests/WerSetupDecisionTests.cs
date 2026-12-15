using LogGrokCore.Bootstrap;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests;

[TestClass]
public class WerSetupDecisionTests
{
    [DataTestMethod]
    [DataRow(5, 5)]
    [DataRow(5, 10)]
    [DataRow(5, -1)]
    public void Decide_DefaultSettingsWithOldRegistryKey_ReturnsNone(int maxDumpsCount, int registryDumpCount)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: false,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: false,
            registryDumpCount: registryDumpCount);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.None, action);
    }

    [DataTestMethod]
    [DataRow(1, null)]
    [DataRow(20, null)]
    [DataRow(20, 5)]
    [DataRow(0, 5)]
    [DataRow(-3, null)]
    public void Decide_DumpsOffWithChangedMaxDumpsCount_ReturnsNone(int maxDumpsCount, int? registryDumpCount)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: false,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: false,
            registryDumpCount: registryDumpCount);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.None, action);
    }

    [DataTestMethod]
    [DataRow(5, 5)]
    [DataRow(5, 10)]
    [DataRow(1, -1)]
    public void Decide_DumpsOffWithMarkerAndRegistryKeyPresent_ReturnsDisable(int maxDumpsCount, int registryDumpCount)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: false,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: true,
            registryDumpCount: registryDumpCount);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.Disable, action);
    }

    [TestMethod]
    public void Decide_DumpsOffWithMarkerAndRegistryKeyAbsent_ReturnsNone()
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: false,
            maxDumpsCount: 5,
            isMarkerFilePresent: true,
            registryDumpCount: null);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.None, action);
    }

    [DataTestMethod]
    [DataRow(5, false)]
    [DataRow(5, true)]
    public void Decide_DumpsOnWithRegistryKeyAbsent_ReturnsEnable(int maxDumpsCount, bool isMarkerFilePresent)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: true,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: isMarkerFilePresent,
            registryDumpCount: null);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.Enable, action);
    }

    [DataTestMethod]
    [DataRow(5, 3, false)]
    [DataRow(5, 10, true)]
    [DataRow(5, -1, true)]
    public void Decide_DumpsOnWithDifferentRegistryDumpCount_ReturnsEnable(
        int maxDumpsCount, int registryDumpCount, bool isMarkerFilePresent)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: true,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: isMarkerFilePresent,
            registryDumpCount: registryDumpCount);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.Enable, action);
    }

    [DataTestMethod]
    [DataRow(5, false)]
    [DataRow(5, true)]
    [DataRow(1, true)]
    public void Decide_DumpsOnWithMatchingRegistryDumpCount_ReturnsNone(int maxDumpsCount, bool isMarkerFilePresent)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: true,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: isMarkerFilePresent,
            registryDumpCount: maxDumpsCount);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.None, action);
    }

    [DataTestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(-100)]
    public void Decide_DumpsOnWithMaxDumpsCountBelowOneAndRegistryCountOne_ReturnsNone(int maxDumpsCount)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: true,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: true,
            registryDumpCount: 1);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.None, action);
    }

    [DataTestMethod]
    [DataRow(0, null)]
    [DataRow(0, 0)]
    [DataRow(0, 2)]
    [DataRow(-5, null)]
    [DataRow(-5, -5)]
    [DataRow(-5, 0)]
    [DataRow(-5, 2)]
    public void Decide_DumpsOnWithMaxDumpsCountBelowOneAndRegistryCountNotOne_ReturnsEnable(
        int maxDumpsCount, int? registryDumpCount)
    {
        var action = EntryPoint.DecideErrorReportingAction(
            isCrashDumpsEnabled: true,
            maxDumpsCount: maxDumpsCount,
            isMarkerFilePresent: false,
            registryDumpCount: registryDumpCount);

        Assert.AreEqual(EntryPoint.ErrorReportingAction.Enable, action);
    }
}
