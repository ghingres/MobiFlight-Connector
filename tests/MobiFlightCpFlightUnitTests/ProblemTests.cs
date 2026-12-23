using MobiFlightCpFlight.Session;
using Newtonsoft.Json.Linq;

namespace MobiFlightCpFlight.Session.Tests
{
    [TestClass]
    public class ProblemTests
    {
        [TestMethod]
        public void Serialize_ShouldSendTheCodeAsItsName_WhenProblemIsConvertedToJson()
        {
            // Arrange: the frontend looks the translation up by this exact text.
            var problem = new CpFlightProblem(CpFlightProblemCode.NameInvalid, "bad name");

            // Act
            var json = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(problem));

            // Assert
            Assert.AreEqual("NameInvalid", (string)json["Code"]);
            Assert.AreEqual("bad name", (string)json["Name"]);
            Assert.AreEqual(JTokenType.Null, json["Detail"].Type);
        }

        [TestMethod]
        public void Serialize_ShouldSendTheDetail_WhenTheSaveFailed()
        {
            // Arrange
            var problem = new CpFlightProblem(CpFlightProblemCode.SaveFailed, detail: "The file is locked.");

            // Act
            var json = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(problem));

            // Assert
            Assert.AreEqual("SaveFailed", (string)json["Code"]);
            Assert.AreEqual("The file is locked.", (string)json["Detail"]);
        }

        [TestMethod]
        public void Describe_ShouldGiveASentence_WhenCalledForEveryCode()
        {
            // Arrange
            var codes = Enum.GetValues<CpFlightProblemCode>();

            // Act
            var sentences = codes.Select(code => new CpFlightProblem(code, "1", "reason").Describe()).ToList();

            // Assert
            Assert.HasCount(codes.Length, sentences);
            Assert.IsTrue(sentences.All(sentence => sentence.Length > 10));
        }

        [TestMethod]
        public void Describe_ShouldNameThePanel_WhenTheProblemBelongsToOne()
        {
            // Arrange
            var problem = new CpFlightProblem(CpFlightProblemCode.PortInvalid, "2");

            // Act
            var sentence = problem.Describe();

            // Assert
            StringAssert.Contains(sentence, "Panel 2");
        }

        [TestMethod]
        [DataRow("MCP737EL", "1", "JS-CPFLIGHT-MCP737EL-1")]
        [DataRow("mcp737pro", "Left", "JS-CPFLIGHT-MCP737PRO-Left")]
        [DataRow("MCP 737", "1", "JS-CPFLIGHT-MCP-737-1")]
        public void ControllerSerialFor_ShouldBuildTheSerialMobiFlightLooksUp_WhenModelAndNameAreGiven(string model, string name, string expected)
        {
            // Arrange
            // Act
            var serial = CpFlightEndpoint.ControllerSerialFor(model, name);

            // Assert
            Assert.AreEqual(expected, serial);
        }

        [TestMethod]
        public void ControllerSerial_ShouldMatchControllerSerialFor_WhenEndpointIsBuilt()
        {
            // Arrange
            var endpoint = new CpFlightEndpoint { Name = "Left", Model = "MCP737PRO" };

            // Act
            var serial = endpoint.ControllerSerial;

            // Assert
            Assert.AreEqual(CpFlightEndpoint.ControllerSerialFor("MCP737PRO", "Left"), serial);
        }
    }
}
