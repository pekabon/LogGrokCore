using System;
using System.Globalization;
using LogGrokCore.Correlator.Time;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Correlator.Tests.Time
{
    [TestClass]
    public class LogTimestampResolverTests
    {
        private static long TicksOf(string text)
        {
            return DateTime.ParseExact(text, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture).Ticks;
        }

        [TestMethod]
        public void ResolvesDateWithSpaceAndFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("2024-03-05 10:20:30.123", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-05 10:20:30.123"), ticks);
        }

        [TestMethod]
        public void ResolvesDateWithSpaceWithoutFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("2024-03-05 10:20:30", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-05 10:20:30.000"), ticks);
        }

        [TestMethod]
        public void ResolvesDateWithTAndFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("2024-03-05T10:20:30.123", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-05 10:20:30.123"), ticks);
        }

        [TestMethod]
        public void ResolvesDateWithTWithoutFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("2024-03-05T10:20:30", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-05 10:20:30.000"), ticks);
        }

        [TestMethod]
        public void ResolvesDottedDateWithFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("05.03.2024 10:20:30.123", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-05 10:20:30.123"), ticks);
        }

        [TestMethod]
        public void ResolvesDottedDateWithoutFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("05.03.2024 10:20:30", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-05 10:20:30.000"), ticks);
        }

        [TestMethod]
        public void ResolvesTimeOnlyWithDotFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("10:20:30.123", out var ticks));
            var value = new DateTime(ticks);
            Assert.AreEqual(new TimeSpan(10, 20, 30) + TimeSpan.FromMilliseconds(123), value.TimeOfDay);
        }

        [TestMethod]
        public void ResolvesTimeOnlyWithCommaFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("10:20:30,123", out var ticks));
            var value = new DateTime(ticks);
            Assert.AreEqual(new TimeSpan(10, 20, 30) + TimeSpan.FromMilliseconds(123), value.TimeOfDay);
        }

        [TestMethod]
        public void ResolvesTimeOnlyWithoutFraction()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("10:20:30", out var ticks));
            Assert.AreEqual(new TimeSpan(10, 20, 30), new DateTime(ticks).TimeOfDay);
        }

        [TestMethod]
        public void RejectsTextInNoFormat()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsFalse(resolver.TryResolve("5th of March", out var ticks));
            Assert.AreEqual(0, ticks);
        }

        [TestMethod]
        public void RejectsNullText()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsFalse(resolver.TryResolve(null, out var ticks));
            Assert.AreEqual(0, ticks);
        }

        [TestMethod]
        public void RejectsTextWithWrongFractionSeparator()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsFalse(resolver.TryResolve("2024-03-05 10:20:30,123", out _));
        }

        [TestMethod]
        public void TimeOnlyGoesOverMidnightTwoMillisecondsApart()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("23:59:59.999", out var beforeMidnight));
            Assert.IsTrue(resolver.TryResolve("00:00:00.001", out var afterMidnight));
            Assert.AreEqual(TimeSpan.FromMilliseconds(2), new TimeSpan(afterMidnight - beforeMidnight));
        }

        [TestMethod]
        public void EarlierTimeOnlyAddsOneDayToTimeBefore()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("10:00:00", out var first));
            Assert.IsTrue(resolver.TryResolve("09:00:00", out var second));
            Assert.AreEqual(TimeSpan.FromHours(23), new TimeSpan(second - first));
        }

        [TestMethod]
        public void TimeOnlyContinuesOnDateOfPreviousLine()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("2024-03-05 23:30:00", out _));
            Assert.IsTrue(resolver.TryResolve("07:30:00", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-06 07:30:00.000"), ticks);
        }

        [TestMethod]
        public void DateLineResetsTheBaseForNextTimeOnlyLine()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("2024-03-05 10:00:00", out _));
            Assert.IsTrue(resolver.TryResolve("2024-04-08 09:00:00", out _));
            Assert.IsTrue(resolver.TryResolve("11:30:00", out var ticks));
            Assert.AreEqual(TicksOf("2024-04-08 11:30:00.000"), ticks);
        }

        [TestMethod]
        public void FailedLineKeepsTimeBefore()
        {
            var resolver = new LogTimestampResolver();
            Assert.IsTrue(resolver.TryResolve("2024-03-05 10:00:00", out _));
            Assert.IsFalse(resolver.TryResolve("not a time", out _));
            Assert.IsTrue(resolver.TryResolve("10:00:01", out var ticks));
            Assert.AreEqual(TicksOf("2024-03-05 10:00:01.000"), ticks);
        }
    }
}
