using System;
using System.IO;
using LogGrokCore.Bootstrap;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests;

[TestClass]
public class CommandLineTests
{
    [TestMethod]
    public void Parse_ZeroArguments_ReturnsNoCommandNoFilesAndNoInvalidPaths()
    {
        var result = CommandLine.Parse(Array.Empty<string>());

        Assert.IsNull(result.Command);
        Assert.AreEqual(0, result.Files.Length);
        Assert.AreEqual(0, result.InvalidPaths.Length);
    }

    [TestMethod]
    public void Parse_SingleFile_ReturnsNormalizedFullPath()
    {
        var file = "app.log";

        var result = CommandLine.Parse(new[] { file });

        Assert.IsNull(result.Command);
        CollectionAssert.AreEqual(new[] { Path.GetFullPath(file) }, result.Files);
        Assert.AreEqual(0, result.InvalidPaths.Length);
    }

    [TestMethod]
    public void Parse_TwoFiles_ReturnsBothFullPathsInOrder()
    {
        var first = "first.log";
        var second = @"logs\second.log";

        var result = CommandLine.Parse(new[] { first, second });

        Assert.IsNull(result.Command);
        CollectionAssert.AreEqual(
            new[] { Path.GetFullPath(first), Path.GetFullPath(second) },
            result.Files);
        Assert.AreEqual(0, result.InvalidPaths.Length);
    }

    [TestMethod]
    public void Parse_MoreThanTwoFiles_ReturnsAllFullPathsInOrder()
    {
        var first = "a.log";
        var second = @"dir\b.log";
        var third = @"dir\sub\c.log";
        var fourth = @"C:\logs\d.log";

        var result = CommandLine.Parse(new[] { first, second, third, fourth });

        Assert.IsNull(result.Command);
        CollectionAssert.AreEqual(
            new[]
            {
                Path.GetFullPath(first),
                Path.GetFullPath(second),
                Path.GetFullPath(third),
                Path.GetFullPath(fourth)
            },
            result.Files);
        Assert.AreEqual(0, result.InvalidPaths.Length);
    }

    [DataTestMethod]
    [DataRow(CommandLine.EnableWerOnly)]
    [DataRow(CommandLine.DisableWerOnly)]
    public void Parse_SingleCommand_ReturnsCommandAndNoFiles(string command)
    {
        var result = CommandLine.Parse(new[] { command });

        Assert.AreEqual(command, result.Command);
        Assert.AreEqual(0, result.Files.Length);
        Assert.AreEqual(0, result.InvalidPaths.Length);
    }

    [DataTestMethod]
    [DataRow(CommandLine.EnableWerOnly, "app.log")]
    [DataRow(CommandLine.DisableWerOnly, "app.log")]
    [DataRow("app.log", CommandLine.EnableWerOnly)]
    [DataRow("app.log", CommandLine.DisableWerOnly)]
    public void Parse_CommandTogetherWithFile_ReturnsNoCommandAndParsesAllAsFiles(string first, string second)
    {
        var result = CommandLine.Parse(new[] { first, second });

        Assert.IsNull(result.Command);
        CollectionAssert.AreEqual(
            new[] { Path.GetFullPath(first), Path.GetFullPath(second) },
            result.Files);
        Assert.AreEqual(0, result.InvalidPaths.Length);
    }

    [TestMethod]
    public void Parse_UnknownSingleArgument_ReturnsNoCommandAndParsesAsFile()
    {
        var arg = "UnknownCommand";

        var result = CommandLine.Parse(new[] { arg });

        Assert.IsNull(result.Command);
        CollectionAssert.AreEqual(new[] { Path.GetFullPath(arg) }, result.Files);
        Assert.AreEqual(0, result.InvalidPaths.Length);
    }

    [DataTestMethod]
    [DataRow("")]
    [DataRow("invalid\0path.log")]
    public void Parse_InvalidPath_RecordsInvalidPathWithoutThrowing(string invalidPath)
    {
        var result = CommandLine.Parse(new[] { invalidPath });

        Assert.IsNull(result.Command);
        Assert.AreEqual(0, result.Files.Length);
        CollectionAssert.AreEqual(new[] { invalidPath }, result.InvalidPaths);
    }

    [TestMethod]
    public void Parse_MixOfValidAndInvalidPaths_SeparatesValidFilesAndInvalidPaths()
    {
        var validFirst = "valid1.log";
        var invalidEmpty = "";
        var invalidNullChar = "bad\0file.log";
        var validSecond = @"sub\valid2.log";

        var result = CommandLine.Parse(new[] { validFirst, invalidEmpty, invalidNullChar, validSecond });

        Assert.IsNull(result.Command);
        CollectionAssert.AreEqual(
            new[] { Path.GetFullPath(validFirst), Path.GetFullPath(validSecond) },
            result.Files);
        CollectionAssert.AreEqual(new[] { invalidEmpty, invalidNullChar }, result.InvalidPaths);
    }
}
