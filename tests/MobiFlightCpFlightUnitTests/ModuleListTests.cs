using MobiFlightCpFlight.Protocol;

namespace MobiFlightCpFlight.Protocol.Tests
{
    [TestClass]
    public class ModuleListTests
    {
        // The id list a CPFlight test setup reported: 25 ids, both versions of the NAV radios, sorted by the user.
        private const string FullList =
            "ADF1ADF2ASP1ASP2BRT2BRTINT1CARGOCDU1CDU2COM1COM2EFI1EFI2FIREMIP1M_VHF1M_VHF2NAV1NAV2RADARTRIMWXR2XPNDM_NAV1M_NAV2";

        private static string[] Ids(IEnumerable<CpFlightModuleInfo> modules) => modules.Select(module => module.Id).ToArray();

        #region Catalog

        [TestMethod]
        public void Catalog_ShouldHaveUniqueIds_WhenListed()
        {
            // Arrange
            // Act
            var ids = CpFlightModuleCatalog.All.Select(module => module.Id).ToList();

            // Assert
            Assert.AreEqual(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        }

        [TestMethod]
        [DataRow("NAV1", "NAV1", CpFlightModuleVariant.Standard)]
        [DataRow("M_NAV1", "NAV1", CpFlightModuleVariant.Upgraded)]
        [DataRow("M_VHF2", "VHF2", CpFlightModuleVariant.Upgraded)]
        [DataRow("BRTINT1", "BRTINT1", CpFlightModuleVariant.Standard)]
        public void Catalog_ShouldDeriveSlotAndVariant_WhenIdIsLooked(string id, string slot, CpFlightModuleVariant variant)
        {
            // Arrange
            // Act
            var found = CpFlightModuleCatalog.TryGet(id, out var module);

            // Assert
            Assert.IsTrue(found);
            Assert.AreEqual(slot, module.Slot);
            Assert.AreEqual(variant, module.Variant);
        }

        [TestMethod]
        public void Catalog_ShouldNotFindModule_WhenIdIsUnknown()
        {
            // Arrange
            // Act
            var found = CpFlightModuleCatalog.TryGet("WXR1", out var module);

            // Assert
            Assert.IsFalse(found);
            Assert.IsNull(module);
        }

        [TestMethod]
        public void MatchAt_ShouldReturnLongerId_WhenTwoIdsStartTheSameWay()
        {
            // Arrange
            // "BRTINT1" and "BRT2" both start with "BRT"; only the longer one fits here.
            // Act
            var module = CpFlightModuleCatalog.MatchAt("BRTINT1BRT2", 0);

            // Assert
            Assert.AreEqual("BRTINT1", module.Id);
        }

        [TestMethod]
        [DataRow(null, 0)]
        [DataRow("", 0)]
        [DataRow("EFI1", -1)]
        [DataRow("EFI1", 4)]
        [DataRow("EFI", 0)]
        public void MatchAt_ShouldReturnNull_WhenNoIdFitsAtPosition(string text, int position)
        {
            // Arrange
            // Act
            var module = CpFlightModuleCatalog.MatchAt(text, position);

            // Assert
            Assert.IsNull(module);
        }

        #endregion

        #region Parse

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("   ")]
        public void Parse_ShouldReturnEmptyList_WhenTextIsEmpty(string text)
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse(text);

            // Assert
            Assert.IsTrue(list.IsEmpty);
            Assert.IsEmpty(list.Modules);
            Assert.IsEmpty(list.ActiveModules);
            Assert.IsEmpty(list.UnknownIds);
        }

        [TestMethod]
        public void Parse_ShouldFindEveryModule_WhenFullListIsGiven()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse(FullList);

            // Assert
            Assert.HasCount(25, list.Modules);
            Assert.IsEmpty(list.UnknownIds);
            Assert.IsFalse(list.IsEmpty);
        }

        [TestMethod]
        public void Parse_ShouldKeepReportedOrder_WhenSeveralModulesAreListed()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse("XPNDEFI2COM1");

            // Assert
            CollectionAssert.AreEqual(new[] { "XPND", "EFI2", "COM1" }, Ids(list.Modules));
        }

        [TestMethod]
        public void Parse_ShouldSplitIdsOfDifferentLength_WhenTheyFollowEachOtherWithoutSeparator()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse("BRTINT1BRT2CARGOM_NAV1");

            // Assert
            CollectionAssert.AreEqual(new[] { "BRTINT1", "BRT2", "CARGO", "M_NAV1" }, Ids(list.Modules));
        }

        [TestMethod]
        public void Parse_ShouldUseUpgradedModuleOnly_WhenBothVersionsAreReported()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse("NAV1NAV2M_NAV1M_NAV2COM1");

            // Assert
            CollectionAssert.AreEqual(new[] { "NAV1", "NAV2", "M_NAV1", "M_NAV2", "COM1" }, Ids(list.Modules));
            CollectionAssert.AreEqual(new[] { "M_NAV1", "M_NAV2", "COM1" }, Ids(list.ActiveModules));
            CollectionAssert.AreEqual(new[] { "NAV1", "NAV2" }, Ids(list.SupersededModules));
            Assert.IsTrue(list.IsReported("NAV1"));
            Assert.IsFalse(list.IsActive("NAV1"));
            Assert.IsTrue(list.IsActive("M_NAV1"));
        }

        [TestMethod]
        public void Parse_ShouldUseUpgradedModule_WhenUpgradedIdComesBeforeStandardId()
        {
            // Arrange
            // The order in the text must not matter.
            // Act
            var list = CpFlightModuleList.Parse("M_NAV1NAV1");

            // Assert
            CollectionAssert.AreEqual(new[] { "M_NAV1" }, Ids(list.ActiveModules));
            CollectionAssert.AreEqual(new[] { "NAV1" }, Ids(list.SupersededModules));
        }

        [TestMethod]
        public void Parse_ShouldKeepStandardModule_WhenNoUpgradedVersionIsReported()
        {
            // Arrange
            // Only NAV1 is upgraded; NAV2 stays in use, and M_VHF1 has no standard version at all.
            // Act
            var list = CpFlightModuleList.Parse("NAV1NAV2M_NAV1M_VHF1");

            // Assert
            CollectionAssert.AreEqual(new[] { "NAV2", "M_NAV1", "M_VHF1" }, Ids(list.ActiveModules));
            CollectionAssert.AreEqual(new[] { "NAV1" }, Ids(list.SupersededModules));
        }

        [TestMethod]
        public void Parse_ShouldIgnoreSecondEntry_WhenSameIdIsListedTwice()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse("EFI1EFI1EFI2");

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1", "EFI2" }, Ids(list.Modules));
        }

        [TestMethod]
        public void Parse_ShouldSkipUnknownId_WhenKnownIdsFollow()
        {
            // Arrange
            // "ZZZ9" is not a module this version knows; EFI1 before it and NAV1 after it are still found.
            // Act
            var list = CpFlightModuleList.Parse("EFI1ZZZ9NAV1");

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1", "NAV1" }, Ids(list.Modules));
            CollectionAssert.AreEqual(new[] { "ZZZ9" }, list.UnknownIds.ToArray());
        }

        [TestMethod]
        public void Parse_ShouldKeepUnknownTextAsOneId_WhenItEndsTheText()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse("EFI1WXR1");

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1" }, Ids(list.Modules));
            CollectionAssert.AreEqual(new[] { "WXR1" }, list.UnknownIds.ToArray());
        }

        [TestMethod]
        public void Parse_ShouldReportUnknownIdsOnce_WhenCallbackIsGiven()
        {
            // Arrange
            var reports = new List<string>();

            // Act
            CpFlightModuleList.Parse("EFI1ZZZ9NAV1QQQ", reports.Add);

            // Assert
            Assert.HasCount(1, reports);
            StringAssert.Contains(reports[0], "ZZZ9");
            StringAssert.Contains(reports[0], "QQQ");
        }

        [TestMethod]
        public void Parse_ShouldReportReplacedModule_WhenBothVersionsAreReported()
        {
            // Arrange
            var reports = new List<string>();

            // Act
            CpFlightModuleList.Parse("NAV1M_NAV1", reports.Add);

            // Assert
            Assert.HasCount(1, reports);
            StringAssert.Contains(reports[0], "NAV1");
        }

        [TestMethod]
        public void Parse_ShouldNotReport_WhenAllIdsAreKnownAndNothingIsReplaced()
        {
            // Arrange
            var reports = new List<string>();

            // Act
            CpFlightModuleList.Parse("EFI1EFI2COM1", reports.Add);

            // Assert
            Assert.IsEmpty(reports);
        }

        [TestMethod]
        public void Parse_ShouldNotThrow_WhenReportCallbackThrows()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse("EFI1ZZZ9", _ => throw new InvalidOperationException("log failed"));

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1" }, Ids(list.Modules));
            CollectionAssert.AreEqual(new[] { "ZZZ9" }, list.UnknownIds.ToArray());
        }

        [TestMethod]
        public void Parse_ShouldIgnoreSurroundingWhitespace_WhenTextIsPadded()
        {
            // Arrange
            // Act
            var list = CpFlightModuleList.Parse("  EFI1EFI2 ");

            // Assert
            CollectionAssert.AreEqual(new[] { "EFI1", "EFI2" }, Ids(list.Modules));
            Assert.IsEmpty(list.UnknownIds);
        }

        #endregion
    }
}
