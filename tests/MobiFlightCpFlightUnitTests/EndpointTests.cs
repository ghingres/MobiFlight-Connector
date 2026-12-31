using MobiFlightCpFlight.Session;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class EndpointTests
    {
        #region Serialization

        [TestMethod]
        public void Parse_ShouldRestoreEndpoints_WhenListWasSerialized()
        {
            // Arrange
            var original = new List<CpFlightEndpoint>
            {
                new CpFlightEndpoint { Name = "1", Port = "COM5" },
                new CpFlightEndpoint { Name = "2", Port = "COM7", Enabled = false },
            };

            // Act
            var restored = CpFlightEndpointList.Parse(CpFlightEndpointList.Serialize(original));

            // Assert
            Assert.HasCount(2, restored);
            Assert.AreEqual("COM5", restored[0].Port);
            Assert.AreEqual(CpFlightEndpoint.DefaultModel, restored[0].Model);
            Assert.IsFalse(restored[1].Enabled);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("   ")]
        [DataRow("[]")]
        [DataRow("{not json")]
        [DataRow("\"text\"")]
        public void Parse_ShouldReturnEmptyList_WhenSettingIsEmptyOrBroken(string json)
        {
            // Arrange
            // Act
            var list = CpFlightEndpointList.Parse(json);

            // Assert
            Assert.IsEmpty(list);
        }

        [TestMethod]
        public void Parse_ShouldSkipUnusableEntries_WhenPortOrNameIsMissing()
        {
            // Arrange
            var json = "[{\"Name\":\"1\",\"Port\":\"\"},{\"Name\":\"\",\"Port\":\"COM3\"},{\"Name\":\"3\",\"Port\":\"COM4\"}]";

            // Act
            var list = CpFlightEndpointList.Parse(json);

            // Assert
            Assert.HasCount(1, list);
            Assert.AreEqual("COM4", list[0].Port);
        }

        [TestMethod]
        public void Parse_ShouldKeepTcpEndpoint_WhenHostIsGiven()
        {
            // Arrange
            var json = "[{\"Name\":\"CAPT\",\"Model\":\"CDU737PRO\",\"Type\":\"Tcp\",\"Host\":\"192.168.1.40\",\"TcpPort\":6000}]";

            // Act
            var list = CpFlightEndpointList.Parse(json);

            // Assert
            Assert.HasCount(1, list);
            Assert.AreEqual(CpFlightEndpointType.Tcp, list[0].Type);
            Assert.AreEqual(6000, list[0].TcpPort);
        }

        #endregion

        #region Sides

        [TestMethod]
        public void Serialize_ShouldLeaveOutTheSide_WhenItIsEmpty()
        {
            // Act
            var json = CpFlightEndpointList.Serialize([new CpFlightEndpoint { Name = "1", Port = "COM5" }]);

            // Assert
            Assert.DoesNotContain("Side", json);
            Assert.AreEqual(string.Empty, CpFlightEndpointList.Parse(json)[0].Side);
        }

        [TestMethod]
        [DataRow("", true)]
        [DataRow("CAPT", true)]
        [DataRow("FO", true)]
        [DataRow("OBS", false)]
        public void Validate_ShouldAcceptOnlyTheSidesOfTheModel_WhenASideIsGiven(string side, bool expectedValid)
        {
            // Arrange
            var endpoint = new CpFlightEndpoint { Name = "1", Model = "CDU737PRO", Type = CpFlightEndpointType.Tcp, Host = "192.168.1.50", TcpPort = 6000, Side = side };
            var connections = new Dictionary<string, IReadOnlyList<CpFlightEndpointType>> { ["CDU737PRO"] = [CpFlightEndpointType.Tcp] };
            var sides = new Dictionary<string, IReadOnlyList<string>> { ["CDU737PRO"] = ["CAPT", "FO"] };

            // Act
            var problems = CpFlightEndpointList.Validate(CpFlightEndpointList.Parse(CpFlightEndpointList.Serialize([endpoint])), connections, sides);

            // Assert
            CollectionAssert.AreEqual(expectedValid ? [] : new[] { CpFlightProblemCode.SideInvalid }, problems.Select(problem => problem.Code).ToArray());
        }

        #endregion

        #region Naming and claiming

        [TestMethod]
        public void ControllerSerial_ShouldCombineModelAndName_WhenEndpointIsCreated()
        {
            // Arrange
            var endpoint = new CpFlightEndpoint { Name = "1", Port = "COM5" };

            // Act
            var serial = endpoint.ControllerSerial;

            // Assert
            Assert.AreEqual("JS-CPFLIGHT-MCP737EL-1", serial);
        }

        [TestMethod]
        [DataRow("COM5", true)]
        [DataRow("com5", true)]
        [DataRow("COM6", false)]
        [DataRow("", false)]
        [DataRow(null, false)]
        public void IsPortClaimed_ShouldMatchSerialEndpointPorts_WhenPortIsGiven(string port, bool expected)
        {
            // Arrange
            var endpoints = new[] { new CpFlightEndpoint { Name = "1", Port = "COM5" } };

            // Act
            var claimed = CpFlightEndpointList.IsPortClaimed(endpoints, port);

            // Assert
            Assert.AreEqual(expected, claimed);
        }

        [TestMethod]
        public void IsPortClaimed_ShouldIgnoreTcpEndpoints_WhenPortNameMatchesNothing()
        {
            // Arrange
            var endpoints = new[] { new CpFlightEndpoint { Name = "1", Type = CpFlightEndpointType.Tcp, Host = "10.0.0.1", Port = "COM5" } };

            // Act
            var claimed = CpFlightEndpointList.IsPortClaimed(endpoints, "COM5");

            // Assert
            Assert.IsFalse(claimed);
        }

        [TestMethod]
        public void NextName_ShouldReturnFirstFreeNumber_WhenNamesAreTaken()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "1", Port = "COM5" },
                new CpFlightEndpoint { Name = "3", Port = "COM6" },
            };

            // Act
            var name = CpFlightEndpointList.NextName(endpoints, CpFlightEndpoint.DefaultModel);

            // Assert
            Assert.AreEqual("2", name);
        }

        #endregion

        #region Validation

        // The default model, which can be connected both ways, so these tests look at one fault at a time.
        private static readonly Dictionary<string, IReadOnlyList<CpFlightEndpointType>> KnownModels = new()
        {
            [CpFlightEndpoint.DefaultModel] = new[] { CpFlightEndpointType.Serial, CpFlightEndpointType.Tcp },
        };

        [TestMethod]
        public void Validate_ShouldReturnNoProblems_WhenSerialAndTcpEndpointsAreValid()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "1", Port = "COM5" },
                new CpFlightEndpoint { Name = "2", Type = CpFlightEndpointType.Tcp, Host = "192.168.1.40", TcpPort = 4500 },
            };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.IsEmpty(problems);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("tty0")]
        [DataRow("COM")]
        [DataRow("COM1234")]
        public void Validate_ShouldReportPort_WhenSerialPortIsNotAComPort(string port)
        {
            // Arrange
            var endpoints = new[] { new CpFlightEndpoint { Name = "1", Port = port } };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.PortInvalid, problems[0].Code);
        }

        [TestMethod]
        public void Validate_ShouldReportDuplicate_WhenTwoEndpointsUseTheSameComPortInDifferentCase()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "1", Port = "COM5" },
                new CpFlightEndpoint { Name = "2", Port = "com5" },
            };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.ConnectionInUse, problems[0].Code);
        }

        [TestMethod]
        public void Validate_ShouldReportDuplicate_WhenTwoEndpointsUseTheSameHostAndTcpPort()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "1", Type = CpFlightEndpointType.Tcp, Host = "Panel.local", TcpPort = 4500 },
                new CpFlightEndpoint { Name = "2", Type = CpFlightEndpointType.Tcp, Host = "panel.LOCAL", TcpPort = 4500 },
            };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.ConnectionInUse, problems[0].Code);
        }

        [TestMethod]
        public void Validate_ShouldAcceptSameHost_WhenTcpPortsDiffer()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "1", Type = CpFlightEndpointType.Tcp, Host = "192.168.1.40", TcpPort = 4500 },
                new CpFlightEndpoint { Name = "2", Type = CpFlightEndpointType.Tcp, Host = "192.168.1.40", TcpPort = 6000 },
            };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.IsEmpty(problems);
        }

        [TestMethod]
        [DataRow("", 4500, CpFlightProblemCode.HostMissing)]
        [DataRow("has space", 4500, CpFlightProblemCode.HostMissing)]
        [DataRow("192.168.1.40", 0, CpFlightProblemCode.TcpPortInvalid)]
        [DataRow("192.168.1.40", 65536, CpFlightProblemCode.TcpPortInvalid)]
        public void Validate_ShouldReportAddress_WhenTcpHostOrPortIsNotUsable(string host, int tcpPort, CpFlightProblemCode expectedCode)
        {
            // Arrange
            var endpoints = new[] { new CpFlightEndpoint { Name = "1", Type = CpFlightEndpointType.Tcp, Host = host, TcpPort = tcpPort } };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(expectedCode, problems[0].Code);
        }

        [TestMethod]
        public void Validate_ShouldReportName_WhenNameIsTooLongOrHasOtherCharacters()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "has space", Port = "COM5" },
                new CpFlightEndpoint { Name = new string('a', 17), Port = "COM6" },
            };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(2, problems);
            Assert.IsTrue(problems.All(problem => problem.Code == CpFlightProblemCode.NameInvalid));
        }

        [TestMethod]
        public void Validate_ShouldReportName_WhenTwoEndpointsOfOneModelShareAName()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "1", Port = "COM5" },
                new CpFlightEndpoint { Name = "1", Port = "COM6" },
            };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.NameInUse, problems[0].Code);
        }

        [TestMethod]
        public void Validate_ShouldReportModel_WhenNoDeviceDescriptionExistsForIt()
        {
            // Arrange
            var endpoints = new[] { new CpFlightEndpoint { Name = "1", Model = "CDU737PRO", Port = "COM5" } };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.ModelUnknown, problems[0].Code);
            Assert.AreEqual("1", problems[0].Name);
        }

        [TestMethod]
        public void Validate_ShouldReportEmptyEntry_WhenListContainsNull()
        {
            // Arrange
            var endpoints = new CpFlightEndpoint[] { null };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.EntryEmpty, problems[0].Code);
        }

        #endregion

        #region Connect timeout

        private static CpFlightEndpoint TcpEndpointWithTimeout(int seconds)
            => new() { Name = "1", Model = CpFlightEndpoint.DefaultModel, Type = CpFlightEndpointType.Tcp, Host = "192.168.1.40", TcpPort = 4500, ConnectTimeoutSeconds = seconds };

        [TestMethod]
        public void Parse_ShouldUseTheDefaultModelOfTheConfiguration_WhenTheStoredEntryNamesNone()
        {
            // Arrange
            // Act
            var endpoint = CpFlightEndpointList.Parse("[{\"Name\":\"1\",\"Port\":\"COM5\"}]").Single();

            // Assert
            Assert.AreEqual("MCP737EL", endpoint.Model);
            Assert.AreEqual("JS-CPFLIGHT-MCP737EL-1", endpoint.ControllerSerial);
        }

        [TestMethod]
        public void ConnectTimeoutSeconds_ShouldBeFiveSeconds_WhenNothingWasSet()
        {
            // Arrange
            // Act
            var endpoint = new CpFlightEndpoint();

            // Assert
            Assert.AreEqual(5, endpoint.ConnectTimeoutSeconds);
        }

        [TestMethod]
        public void Parse_ShouldUseTheDefaultTimeout_WhenTheStoredEntryPredatesTheField()
        {
            // Arrange: JSON as stored before the timeout existed
            const string json = "[{\"Name\":\"1\",\"Model\":\"MCP737EL\",\"Type\":\"Tcp\",\"Host\":\"192.168.1.40\",\"TcpPort\":4500,\"Enabled\":true}]";

            // Act
            var endpoints = CpFlightEndpointList.Parse(json);

            // Assert
            Assert.HasCount(1, endpoints);
            Assert.AreEqual(CpFlightEndpoint.DefaultConnectTimeoutSeconds, endpoints[0].ConnectTimeoutSeconds);
        }

        [TestMethod]
        public void Parse_ShouldKeepTheTimeout_WhenListWasSerialized()
        {
            // Arrange
            var json = CpFlightEndpointList.Serialize(new[] { TcpEndpointWithTimeout(12) });

            // Act
            var endpoints = CpFlightEndpointList.Parse(json);

            // Assert
            Assert.AreEqual(12, endpoints[0].ConnectTimeoutSeconds);
        }

        [TestMethod]
        [DataRow(1)]
        [DataRow(5)]
        [DataRow(60)]
        public void Validate_ShouldAcceptTheTimeout_WhenItIsBetweenOneAndSixtySeconds(int seconds)
        {
            // Arrange
            var endpoints = new[] { TcpEndpointWithTimeout(seconds) };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.IsEmpty(problems);
        }

        [TestMethod]
        [DataRow(0)]
        [DataRow(-3)]
        [DataRow(61)]
        public void Validate_ShouldReportTheTimeout_WhenItIsOutsideOneToSixtySeconds(int seconds)
        {
            // Arrange
            var endpoints = new[] { TcpEndpointWithTimeout(seconds) };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.TimeoutInvalid, problems[0].Code);
        }

        [TestMethod]
        public void Validate_ShouldIgnoreTheTimeout_WhenTheEndpointIsSerial()
        {
            // Arrange: a serial endpoint never uses the timeout
            var endpoints = new[] { new CpFlightEndpoint { Name = "1", Model = "MCP737EL", Port = "COM5", ConnectTimeoutSeconds = 0 } };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, KnownModels);

            // Assert
            Assert.IsEmpty(problems);
        }

        [TestMethod]
        public void ConnectionText_ShouldGiveThePortOrHostAndPort_WhenCalled()
        {
            // Arrange
            var serial = new CpFlightEndpoint { Port = "COM5" };
            var tcp = TcpEndpointWithTimeout(5);

            // Act
            // Assert
            Assert.AreEqual("COM5", serial.ConnectionText);
            Assert.AreEqual("192.168.1.40:4500", tcp.ConnectionText);
        }

        #endregion

        #region Model connections

        // The EL and NG are USB only; the PRO can use USB or TCP/IP.
        private static readonly Dictionary<string, IReadOnlyList<CpFlightEndpointType>> ConnectionsByModel = new()
        {
            ["MCP737EL"] = new[] { CpFlightEndpointType.Serial },
            ["MCP737NG"] = new[] { CpFlightEndpointType.Serial },
            ["MCP737PRO"] = new[] { CpFlightEndpointType.Serial, CpFlightEndpointType.Tcp },
        };

        private static CpFlightEndpoint EndpointFor(string model, CpFlightEndpointType type)
            => new() { Name = "1", Model = model, Type = type, Port = "COM5", Host = "192.168.1.40", TcpPort = 4500 };

        [TestMethod]
        [DataRow("MCP737EL")]
        [DataRow("MCP737NG")]
        public void Validate_ShouldReportConnection_WhenUsbOnlyModelUsesTcp(string model)
        {
            // Arrange
            var endpoints = new[] { EndpointFor(model, CpFlightEndpointType.Tcp) };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, ConnectionsByModel);

            // Assert
            Assert.HasCount(1, problems);
            Assert.AreEqual(CpFlightProblemCode.ConnectionNotSupported, problems[0].Code);
        }

        [TestMethod]
        [DataRow("MCP737EL", CpFlightEndpointType.Serial)]
        [DataRow("MCP737NG", CpFlightEndpointType.Serial)]
        [DataRow("MCP737PRO", CpFlightEndpointType.Serial)]
        [DataRow("MCP737PRO", CpFlightEndpointType.Tcp)]
        public void Validate_ShouldReturnNoProblems_WhenModelSupportsTheConnection(string model, CpFlightEndpointType type)
        {
            // Arrange
            var endpoints = new[] { EndpointFor(model, type) };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, ConnectionsByModel);

            // Assert
            Assert.IsEmpty(problems, string.Join(" ", problems.Select(problem => problem.Describe())));
        }

        [TestMethod]
        public void Validate_ShouldReportBothProblems_WhenAnEndpointHasAnUnknownModelAndAnotherUsesTheWrongConnection()
        {
            // Arrange
            var endpoints = new[]
            {
                new CpFlightEndpoint { Name = "1", Model = "CDU737PRO", Port = "COM5" },
                new CpFlightEndpoint { Name = "2", Model = "MCP737EL", Type = CpFlightEndpointType.Tcp, Host = "192.168.1.40", TcpPort = 4500 },
            };

            // Act
            var problems = CpFlightEndpointList.Validate(endpoints, ConnectionsByModel);

            // Assert
            Assert.HasCount(2, problems);
            Assert.AreEqual(CpFlightProblemCode.ModelUnknown, problems[0].Code);
            Assert.AreEqual("1", problems[0].Name);
            Assert.AreEqual(CpFlightProblemCode.ConnectionNotSupported, problems[1].Code);
            Assert.AreEqual("2", problems[1].Name);
        }

        #endregion

        #region Reading the stored list

        [TestMethod]
        public void TryParse_ShouldReturnFalseAndEmptyList_WhenTextIsNotJson()
        {
            // Arrange
            var damagedText = "[{\"Name\": \"1\", ";

            // Act
            var isReadable = CpFlightEndpointList.TryParse(damagedText, out var endpoints, out var error);

            // Assert
            Assert.IsFalse(isReadable);
            Assert.IsEmpty(endpoints);
            Assert.AreNotEqual(string.Empty, error);
        }

        [TestMethod]
        public void TryParse_ShouldReturnFalse_WhenJsonIsNotAList()
        {
            // Arrange
            var notAList = "{\"Name\": \"1\"}";

            // Act
            var isReadable = CpFlightEndpointList.TryParse(notAList, out var endpoints, out _);

            // Assert
            Assert.IsFalse(isReadable);
            Assert.IsEmpty(endpoints);
        }

        [TestMethod]
        public void TryParse_ShouldReturnTrueAndEmptyList_WhenTextIsEmptyOrNull()
        {
            // Arrange
            // Act
            var emptyIsReadable = CpFlightEndpointList.TryParse("  ", out var fromEmpty, out var emptyError);
            var nullTextIsReadable = CpFlightEndpointList.TryParse("null", out var fromNullText, out var nullError);

            // Assert
            Assert.IsTrue(emptyIsReadable);
            Assert.IsTrue(nullTextIsReadable);
            Assert.IsEmpty(fromEmpty);
            Assert.IsEmpty(fromNullText);
            Assert.AreEqual(string.Empty, emptyError);
            Assert.AreEqual(string.Empty, nullError);
        }

        [TestMethod]
        public void TryParse_ShouldReturnTheStoredPanels_WhenTextIsValid()
        {
            // Arrange
            var storedText = CpFlightEndpointList.Serialize([new CpFlightEndpoint { Name = "1", Model = "MCP737EL", Port = "COM5" }]);

            // Act
            var isReadable = CpFlightEndpointList.TryParse(storedText, out var endpoints, out var error);

            // Assert
            Assert.IsTrue(isReadable);
            Assert.HasCount(1, endpoints);
            Assert.AreEqual("COM5", endpoints[0].Port);
            Assert.AreEqual(string.Empty, error);
        }

        [TestMethod]
        public void Parse_ShouldReturnEmptyList_WhenTextIsDamaged()
        {
            // Arrange
            // Act
            var endpoints = CpFlightEndpointList.Parse("not json at all");

            // Assert
            Assert.IsEmpty(endpoints);
        }

        #endregion
    }
}
