using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using YamlDotNet.Serialization;

namespace LogGrokCore.Correlator.Tests
{
    [TestClass]
    public class YamlReferenceTests
    {
        [TestMethod]
        public void DeserializerReadsScalarMapping()
        {
            const string yaml = "a: 1";
            var deserializer = new DeserializerBuilder().Build();
            var dictionary = deserializer.Deserialize<Dictionary<string, string>>(yaml);
            Assert.IsTrue(dictionary.ContainsKey("a"));
        }
    }
}
