using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LogGrokCore.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests;

[TestClass]
public class BaseLogLineViewModelTests
{
    private sealed class TestLogLineViewModel : BaseLogLineViewModel
    {
        public TestLogLineViewModel(int index, Selection markedLines)
            : base(index, markedLines)
        {
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<TestLogLineViewModel> CreateUnreferencedModel(int index, Selection markedLines)
    {
        var model = new TestLogLineViewModel(index, markedLines);
        return new WeakReference<TestLogLineViewModel>(model);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<TestLogLineViewModel>[] CreateUnreferencedModels(Selection markedLines, int count)
    {
        var references = new WeakReference<TestLogLineViewModel>[count];
        for (var i = 0; i < count; i++)
            references[i] = new WeakReference<TestLogLineViewModel>(new TestLogLineViewModel(i, markedLines));
        return references;
    }

    private static void ForceFullGarbageCollection()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    [TestMethod]
    public void UnreferencedModels_AreCollectedByGarbageCollectorWhileSelectionStaysAlive()
    {
        var markedLines = new Selection();
        var weakReferences = CreateUnreferencedModels(markedLines, 10);

        ForceFullGarbageCollection();

        foreach (var weakReference in weakReferences)
            Assert.IsFalse(weakReference.TryGetTarget(out _));

        // Mutating Selection after GC verifies dead handlers are cleaned up safely.
        markedLines.Add(0);
        markedLines.Remove(0);
        GC.KeepAlive(markedLines);
    }

    [TestMethod]
    public void StronglyReferencedModel_StaysAliveAcrossGarbageCollectionAndReceivesIsMarkedNotification()
    {
        var markedLines = new Selection();
        var liveModel = new TestLogLineViewModel(7, markedLines);
        var liveWeakReference = new WeakReference<TestLogLineViewModel>(liveModel);
        var unreferencedWeakReference = CreateUnreferencedModel(8, markedLines);
        var changedProperties = new List<string>();
        PropertyChangedEventHandler handler = (_, args) => changedProperties.Add(args.PropertyName);
        liveModel.PropertyChanged += handler;

        try
        {
            ForceFullGarbageCollection();
            markedLines.Add(7);

            Assert.IsTrue(liveWeakReference.TryGetTarget(out var target));
            Assert.AreSame(liveModel, target);
            Assert.IsFalse(unreferencedWeakReference.TryGetTarget(out _));
            Assert.IsTrue(liveModel.IsMarked);
            CollectionAssert.AreEqual(new[] { nameof(BaseLogLineViewModel.IsMarked) }, changedProperties);
        }
        finally
        {
            liveModel.PropertyChanged -= handler;
            GC.KeepAlive(liveModel);
            GC.KeepAlive(markedLines);
        }
    }

    [TestMethod]
    public void IsMarked_SetTrueAndFalse_UpdatesSelectionAndRaisesPropertyChanged()
    {
        var markedLines = new Selection();
        var model = new TestLogLineViewModel(5, markedLines);
        var changedProperties = new List<string>();
        PropertyChangedEventHandler handler = (_, args) => changedProperties.Add(args.PropertyName);
        model.PropertyChanged += handler;

        try
        {
            Assert.IsFalse(model.IsMarked);
            Assert.AreEqual(0, changedProperties.Count);

            model.IsMarked = true;

            Assert.IsTrue(model.IsMarked);
            Assert.IsTrue(markedLines.Contains(5));
            CollectionAssert.AreEqual(new[] { nameof(BaseLogLineViewModel.IsMarked) }, changedProperties);

            model.IsMarked = false;

            Assert.IsFalse(model.IsMarked);
            Assert.IsFalse(markedLines.Contains(5));
            CollectionAssert.AreEqual(
                new[] { nameof(BaseLogLineViewModel.IsMarked), nameof(BaseLogLineViewModel.IsMarked) },
                changedProperties);
        }
        finally
        {
            model.PropertyChanged -= handler;
        }
    }

    [TestMethod]
    public void MarkedLines_AddRemoveAndClear_RaisesIsMarkedPropertyChanged()
    {
        var markedLines = new Selection();
        var model = new TestLogLineViewModel(3, markedLines);
        var changedProperties = new List<string>();
        PropertyChangedEventHandler handler = (_, args) => changedProperties.Add(args.PropertyName);
        model.PropertyChanged += handler;

        try
        {
            markedLines.Add(3);
            Assert.IsTrue(model.IsMarked);

            markedLines.Remove(3);
            Assert.IsFalse(model.IsMarked);

            markedLines.Add(3);
            markedLines.Clear();
            Assert.IsFalse(model.IsMarked);

            CollectionAssert.AreEqual(
                new[]
                {
                    nameof(BaseLogLineViewModel.IsMarked),
                    nameof(BaseLogLineViewModel.IsMarked),
                    nameof(BaseLogLineViewModel.IsMarked),
                    nameof(BaseLogLineViewModel.IsMarked)
                },
                changedProperties);
        }
        finally
        {
            model.PropertyChanged -= handler;
        }
    }

    [TestMethod]
    public void IsMarked_OtherLineMarked_RemainsFalseForUnmarkedLine()
    {
        var markedLines = new Selection();
        var unmarkedModel = new TestLogLineViewModel(10, markedLines);
        var markedModel = new TestLogLineViewModel(11, markedLines);

        markedLines.Add(11);

        Assert.IsFalse(unmarkedModel.IsMarked);
        Assert.IsTrue(markedModel.IsMarked);
    }
}
