using System;
using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Correlator.Detection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Correlator.Tests.Detection
{
    [TestClass]
    public class ConditionExpressionTests
    {
        private static IReadOnlyList<Selection> MakeSelections(params string[] names)
        {
            return names.Select(name => new Selection(name, Array.Empty<FieldCondition>())).ToArray();
        }

        private static ConditionExpression Parse(string condition)
        {
            return ConditionExpression.Parse(condition, MakeSelections("a", "b", "c"));
        }

        private static bool Evaluate(string condition, params bool[] results)
        {
            return Parse(condition).Evaluate(results);
        }

        [TestMethod]
        public void SelectionNameOperandEvaluatesItsResult()
        {
            Assert.IsTrue(Evaluate("a", true, false, false));
            Assert.IsFalse(Evaluate("b", true, false, false));
        }

        [TestMethod]
        public void OrOperatorEvaluatesAsLogicalOr()
        {
            Assert.IsFalse(Evaluate("a or b", false, false, false));
            Assert.IsTrue(Evaluate("a or b", true, false, false));
            Assert.IsTrue(Evaluate("a or b", false, true, false));
        }

        [TestMethod]
        public void AndOperatorEvaluatesAsLogicalAnd()
        {
            Assert.IsTrue(Evaluate("a and b", true, true, false));
            Assert.IsFalse(Evaluate("a and b", true, false, false));
        }

        [TestMethod]
        public void NotOperatorNegatesItsOperand()
        {
            Assert.IsTrue(Evaluate("not a", false, false, false));
            Assert.IsFalse(Evaluate("not a", true, false, false));
        }

        [TestMethod]
        public void NotBindsStrongerThanAnd()
        {
            Assert.IsFalse(Evaluate("not a and b", false, false, false));
            Assert.IsTrue(Evaluate("not a and b", false, true, false));
        }

        [TestMethod]
        public void AndBindsStrongerThanOr()
        {
            Assert.IsTrue(Evaluate("a or b and c", true, false, false));
            Assert.IsFalse(Evaluate("a or b and c", false, true, false));
            Assert.IsTrue(Evaluate("a or b and c", false, true, true));
        }

        [TestMethod]
        public void ParenthesesChangeTheBinding()
        {
            Assert.IsTrue(Evaluate("not (a and b)", true, false, false));
            Assert.IsFalse(Evaluate("not (a and b)", true, true, false));
            Assert.IsFalse(Evaluate("(a or b) and c", true, false, false));
            Assert.IsTrue(Evaluate("(a or b) and c", true, false, true));
        }

        [TestMethod]
        public void AllOfThemRequiresEverySelection()
        {
            Assert.IsTrue(Evaluate("all of them", true, true, true));
            Assert.IsFalse(Evaluate("all of them", true, false, true));
        }

        [TestMethod]
        public void NumberOfThemRequiresAtLeastThatMany()
        {
            Assert.IsFalse(Evaluate("2 of them", true, false, false));
            Assert.IsTrue(Evaluate("2 of them", true, true, false));
            Assert.IsTrue(Evaluate("2 of them", true, true, true));
            Assert.IsTrue(Evaluate("1 of them", false, false, true));
        }

        [TestMethod]
        public void KeywordsCompareWithoutRegardForCase()
        {
            Assert.IsFalse(Evaluate("NOT a AND b", true, true, false));
            Assert.IsTrue(Evaluate("All OF THEM", true, true, true));
            Assert.IsTrue(Evaluate("A Or B", true, false, false));
        }

        [TestMethod]
        public void SyntaxErrorThrowsFormatExceptionWithPosition()
        {
            var exception = Assert.ThrowsException<FormatException>(() => Parse("a and"));
            StringAssert.Contains(exception.Message, "position");
            StringAssert.Contains(exception.Message, "5");
        }

        [TestMethod]
        public void UnexpectedTokenThrowsFormatException()
        {
            Assert.ThrowsException<FormatException>(() => Parse("(a"));
            Assert.ThrowsException<FormatException>(() => Parse("a b"));
            Assert.ThrowsException<FormatException>(() => Parse("a)"));
            Assert.ThrowsException<FormatException>(() => Parse("2 them"));
        }

        [TestMethod]
        public void UnknownSelectionThrowsFormatExceptionWithPosition()
        {
            var exception = Assert.ThrowsException<FormatException>(
                () => ConditionExpression.Parse("missing", MakeSelections("a")));
            StringAssert.Contains(exception.Message, "missing");
            StringAssert.Contains(exception.Message, "position 0");
        }
    }
}
