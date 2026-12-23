namespace MobiFlightCpFlight.Values.Tests
{
    [TestClass]
    public class OffsetStoreTests
    {
        private const int Nav1Offset = 0x0350;
        private const int Nav2Offset = 0x0352;
        private const string FileA = "mcp.cpflight.json";
        private const string FileB = "efis.cpflight.json";

        private List<string> reportedProblems;
        private CpFlightOffsetStore storeUnderTest;

        [TestInitialize]
        public void Setup()
        {
            reportedProblems = [];
            storeUnderTest = new CpFlightOffsetStore(problem => reportedProblems.Add(problem));
        }

        [TestMethod]
        public void Declare_ShouldAcceptTheOffset_WhenSizeAndEncodingAreValid()
        {
            // Act
            var accepted = storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);

            // Assert
            Assert.IsTrue(accepted);
            Assert.IsTrue(storeUnderTest.IsDeclared(Nav1Offset));
            Assert.IsEmpty(reportedProblems);
        }

        [TestMethod]
        public void Declare_ShouldStayHarmless_WhenTheSameDeclarationIsMadeTwice()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            storeUnderTest.Write(Nav1Offset, 2, 5152);

            // Act
            var accepted = storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileB);

            // Assert
            Assert.IsTrue(accepted);
            Assert.IsEmpty(reportedProblems);
            Assert.IsTrue(storeUnderTest.TryRead(Nav1Offset, out var value));
            Assert.AreEqual(5152L, value);
        }

        [TestMethod]
        [DataRow(-1, 2)]
        [DataRow(0x10000, 2)]
        [DataRow(Nav1Offset, 0)]
        [DataRow(Nav1Offset, 3)]
        [DataRow(Nav1Offset, 8)]
        public void Declare_ShouldRejectTheOffsetAndReportIt_WhenOffsetOrSizeIsInvalid(int offset, int size)
        {
            // Act
            var accepted = storeUnderTest.Declare(offset, size, CpFlightValueEncoding.Unsigned, FileA);

            // Assert
            Assert.IsFalse(accepted);
            Assert.IsFalse(storeUnderTest.IsDeclared(offset));
            Assert.HasCount(1, reportedProblems);
            StringAssert.Contains(reportedProblems[0], FileA);
        }

        [TestMethod]
        [DataRow(4, CpFlightValueEncoding.Bcd)]
        [DataRow(2, CpFlightValueEncoding.Unsigned)]
        public void Declare_ShouldBlockTheOffsetForBothFiles_WhenTheSecondDeclarationDisagrees(int size, CpFlightValueEncoding encoding)
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            storeUnderTest.Write(Nav1Offset, 2, 5152);

            // Act
            var accepted = storeUnderTest.Declare(Nav1Offset, size, encoding, FileB);
            var writeResult = storeUnderTest.Write(Nav1Offset, 2, 5000);

            // Assert
            Assert.IsFalse(accepted);
            Assert.AreEqual(CpFlightWriteResult.Conflicted, writeResult);
            Assert.IsFalse(storeUnderTest.TryRead(Nav1Offset, out _), "A blocked offset must not hand out a value.");
            Assert.HasCount(1, reportedProblems);
            StringAssert.Contains(reportedProblems[0], FileA);
            StringAssert.Contains(reportedProblems[0], FileB);
        }

        [TestMethod]
        public void Declare_ShouldKeepRefusingTheOffset_WhenItWasBlockedBefore()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            storeUnderTest.Declare(Nav1Offset, 4, CpFlightValueEncoding.Bcd, FileB);

            // Act: even a declaration equal to the first one cannot bring it back.
            var accepted = storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);

            // Assert
            Assert.IsFalse(accepted);
            Assert.HasCount(1, reportedProblems);
        }

        [TestMethod]
        public void Write_ShouldReportChangedThenUnchanged_WhenTheSameValueIsWrittenTwice()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);

            // Act
            var first = storeUnderTest.Write(Nav1Offset, 2, 5152);
            var second = storeUnderTest.Write(Nav1Offset, 2, 5152);
            var third = storeUnderTest.Write(Nav1Offset, 2, 2048);

            // Assert
            Assert.AreEqual(CpFlightWriteResult.Changed, first);
            Assert.AreEqual(CpFlightWriteResult.Unchanged, second);
            Assert.AreEqual(CpFlightWriteResult.Changed, third);
            Assert.IsTrue(storeUnderTest.TryRead(Nav1Offset, out var value));
            Assert.AreEqual(2048L, value);
        }

        [TestMethod]
        public void Write_ShouldIgnoreTheValueAndReportOnce_WhenTheOffsetIsNotDeclared()
        {
            // Act
            var first = storeUnderTest.Write(Nav2Offset, 2, 6039);
            var second = storeUnderTest.Write(Nav2Offset, 2, 6040);
            storeUnderTest.Write(Nav1Offset, 2, 1);

            // Assert
            Assert.AreEqual(CpFlightWriteResult.Undeclared, first);
            Assert.AreEqual(CpFlightWriteResult.Undeclared, second);
            Assert.IsFalse(storeUnderTest.TryRead(Nav2Offset, out _));
            Assert.HasCount(2, reportedProblems, "One report for each distinct offset, not one per write.");
            StringAssert.Contains(reportedProblems[0], "0352");
            StringAssert.Contains(reportedProblems[1], "0350");
        }

        [TestMethod]
        public void Write_ShouldIgnoreTheValueAndReportOnce_WhenTheSizeDiffersFromTheDeclaration()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);

            // Act
            var first = storeUnderTest.Write(Nav1Offset, 4, 5152);
            var second = storeUnderTest.Write(Nav1Offset, 4, 5153);

            // Assert
            Assert.AreEqual(CpFlightWriteResult.SizeMismatch, first);
            Assert.AreEqual(CpFlightWriteResult.SizeMismatch, second);
            Assert.IsFalse(storeUnderTest.TryRead(Nav1Offset, out _));
            Assert.HasCount(1, reportedProblems);
            StringAssert.Contains(reportedProblems[0], FileA);
        }

        [TestMethod]
        [DataRow(1, 255L, true)]
        [DataRow(1, 256L, false)]
        [DataRow(1, -128L, true)]
        [DataRow(1, -129L, false)]
        [DataRow(2, 65535L, true)]
        [DataRow(2, 65536L, false)]
        [DataRow(2, -32768L, true)]
        [DataRow(2, -32769L, false)]
        [DataRow(4, 4294967295L, true)]
        [DataRow(4, 4294967296L, false)]
        [DataRow(4, -2147483648L, true)]
        [DataRow(4, -2147483649L, false)]
        public void Write_ShouldAcceptOnlyValuesThatFitTheSize_WhenTheValueIsAtTheEdgeOfTheRange(int size, long value, bool expectedToFit)
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, size, CpFlightValueEncoding.Signed, FileA);

            // Act
            var result = storeUnderTest.Write(Nav1Offset, size, value);

            // Assert
            Assert.AreEqual(expectedToFit ? CpFlightWriteResult.Changed : CpFlightWriteResult.OutOfRange, result);
            Assert.AreEqual(expectedToFit, storeUnderTest.TryRead(Nav1Offset, out _));
        }

        [TestMethod]
        public void TryRead_ShouldReturnFalse_WhenNothingWasWrittenYet()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);

            // Act
            var found = storeUnderTest.TryRead(Nav1Offset, out var value);

            // Assert
            Assert.IsFalse(found);
            Assert.AreEqual(0L, value);
        }

        [TestMethod]
        public void Clear_ShouldForgetValuesButKeepDeclarations_WhenValuesWereWritten()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            storeUnderTest.Write(Nav1Offset, 2, 5152);

            // Act
            storeUnderTest.Clear();

            // Assert
            Assert.IsFalse(storeUnderTest.TryRead(Nav1Offset, out _));
            Assert.IsTrue(storeUnderTest.IsDeclared(Nav1Offset));
        }

        [TestMethod]
        public void Clear_ShouldRaiseNoEvent_WhenValuesWereWritten()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            storeUnderTest.Write(Nav1Offset, 2, 5152);
            var raised = new List<CpFlightValueChangedEventArgs>();
            storeUnderTest.ValueChanged += (sender, e) => raised.Add(e);

            // Act
            storeUnderTest.Clear();

            // Assert
            Assert.IsEmpty(raised);
        }

        [TestMethod]
        public void Write_ShouldCountAsChanged_WhenTheSameValueIsWrittenFirstAfterAClear()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            storeUnderTest.Write(Nav1Offset, 2, 5152);
            storeUnderTest.Clear();
            var raised = new List<CpFlightValueChangedEventArgs>();
            storeUnderTest.ValueChanged += (sender, e) => raised.Add(e);

            // Act
            var result = storeUnderTest.Write(Nav1Offset, 2, 5152);

            // Assert
            Assert.AreEqual(CpFlightWriteResult.Changed, result);
            Assert.HasCount(1, raised);
            Assert.IsNull(raised[0].PreviousValue);
        }

        [TestMethod]
        public void ValueChanged_ShouldCarryTheOldAndNewValue_WhenAValueChanges()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            var raised = new List<CpFlightValueChangedEventArgs>();
            storeUnderTest.ValueChanged += (sender, e) => raised.Add(e);

            // Act
            storeUnderTest.Write(Nav1Offset, 2, 5152);
            storeUnderTest.Write(Nav1Offset, 2, 5152);
            storeUnderTest.Write(Nav1Offset, 2, 2048);

            // Assert: the repeated value raised nothing.
            Assert.HasCount(2, raised);
            Assert.AreEqual(Nav1Offset, raised[0].Offset);
            Assert.AreEqual(2, raised[0].Size);
            Assert.AreEqual(5152L, raised[0].Value);
            Assert.IsNull(raised[0].PreviousValue);
            Assert.AreEqual(2048L, raised[1].Value);
            Assert.AreEqual(5152L, raised[1].PreviousValue);
        }

        [TestMethod]
        public void ValueChanged_ShouldLetTheSubscriberReadAndWriteTheStore_WhenTheEventIsRaised()
        {
            // Arrange: the event is raised after the lock is released, so a subscriber can call back in.
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            storeUnderTest.Declare(Nav2Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            long readInsideHandler = -1;
            storeUnderTest.ValueChanged += (sender, e) =>
            {
                storeUnderTest.TryRead(e.Offset, out readInsideHandler);
                if (e.Offset == Nav1Offset) storeUnderTest.Write(Nav2Offset, 2, 6039);
            };

            // Act
            storeUnderTest.Write(Nav1Offset, 2, 5152);

            // Assert
            Assert.AreEqual(6039L, readInsideHandler, "The last handler call was the one for NAV2.");
            Assert.IsTrue(storeUnderTest.TryRead(Nav2Offset, out var nav2));
            Assert.AreEqual(6039L, nav2);
        }

        [TestMethod]
        public void ValueChanged_ShouldReportTheFailureAndRunTheOtherSubscribers_WhenOneSubscriberThrows()
        {
            // Arrange
            storeUnderTest.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            var secondSubscriberRan = false;
            storeUnderTest.ValueChanged += (sender, e) => throw new InvalidOperationException("boom");
            storeUnderTest.ValueChanged += (sender, e) => secondSubscriberRan = true;

            // Act
            var result = storeUnderTest.Write(Nav1Offset, 2, 5152);

            // Assert
            Assert.AreEqual(CpFlightWriteResult.Changed, result);
            Assert.IsTrue(secondSubscriberRan);
            Assert.HasCount(1, reportedProblems);
            StringAssert.Contains(reportedProblems[0], "boom");
            StringAssert.Contains(reportedProblems[0], "0350");
        }

        [TestMethod]
        public void Write_ShouldStillStoreTheValue_WhenTheProblemCallbackThrows()
        {
            // Arrange
            var store = new CpFlightOffsetStore(problem => throw new InvalidOperationException("log failed"));
            store.Declare(Nav1Offset, 2, CpFlightValueEncoding.Bcd, FileA);
            store.ValueChanged += (sender, e) => throw new InvalidOperationException("boom");

            // Act
            var undeclared = store.Write(Nav2Offset, 2, 1);
            var changed = store.Write(Nav1Offset, 2, 5152);

            // Assert
            Assert.AreEqual(CpFlightWriteResult.Undeclared, undeclared);
            Assert.AreEqual(CpFlightWriteResult.Changed, changed);
            Assert.IsTrue(store.TryRead(Nav1Offset, out var value));
            Assert.AreEqual(5152L, value);
        }

        [TestMethod]
        public void Write_ShouldKeepEveryValue_WhenManyThreadsWriteDifferentOffsetsAtOnce()
        {
            // Arrange
            const int offsetCount = 64;
            const int writesPerOffset = 200;
            for (var offset = 0; offset < offsetCount; offset++)
            {
                storeUnderTest.Declare(offset, 4, CpFlightValueEncoding.Unsigned, FileA);
            }

            var changedEvents = 0;
            storeUnderTest.ValueChanged += (sender, e) => Interlocked.Increment(ref changedEvents);

            // Act: every thread owns one offset and writes 1..200 to it.
            Parallel.For(0, offsetCount, offset =>
            {
                for (var value = 1; value <= writesPerOffset; value++)
                {
                    storeUnderTest.Write(offset, 4, value);
                }
            });

            // Assert
            Assert.AreEqual(offsetCount * writesPerOffset, changedEvents);
            for (var offset = 0; offset < offsetCount; offset++)
            {
                Assert.IsTrue(storeUnderTest.TryRead(offset, out var value));
                Assert.AreEqual((long)writesPerOffset, value);
            }
        }
    }
}
