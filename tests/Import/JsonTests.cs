using System.Collections.Generic;
using System.Linq;
using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
    public class JsonTests
    {
        [Test]
        public void ReadsGameDataAsLenientlyAsTheGame()
        {
            var j = Json.Parse("﻿{ // a comment\n \"a\": [1, 2, ], /* more */ \"b\": { \"c\": \"x\\ny\", }, }");
            Assert.That(Json.Arr(j, "a").Count, Is.EqualTo(2));
            Assert.That(Json.Str(Json.Obj(j, "b"), "c"), Is.EqualTo("x\ny"));
        }

        [Test]
        public void WritesWhatItReads()
        {
            var j = Json.Parse("{\"Id\":\"mechdef_x\",\"Cost\":1000,\"Ratio\":0.5,\"On\":true,\"None\":null,\"Tags\":{\"items\":[\"a\",\"b\"]}}");
            var again = Json.Parse(Json.Write(j));
            Assert.That(Json.Write(again), Is.EqualTo(Json.Write(j)));
            Assert.That(Json.Write(j), Does.Contain("\"Cost\": 1000,"));
            Assert.That(Json.Tags(again, "Tags"), Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void BadJsonIsAnErrorNotACrash()
        {
            Assert.That(Json.TryParse("{\"a\": ", out string err), Is.Null);
            Assert.That(err, Does.Contain("line 1"));
        }
    }
}
