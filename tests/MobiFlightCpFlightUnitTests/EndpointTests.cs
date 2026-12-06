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
    }
}
