using System;
using System.Text;
using NUnit.Framework;

namespace TGF.Game.SDK.Authentication.Apple.Tests.Editor
{
    public sealed class AppleAuthenticationProtocolTests
    {
        private const string RequestId = "0123456789abcdef0123456789abcdef";

        [Test]
        public void TryParseNativeResponse_ValidSuccess_ProducesOnlyExpectedCredentials()
        {
            const string payload = "{\"schemaVersion\":1,\"requestId\":\"0123456789abcdef0123456789abcdef\",\"status\":\"succeeded\",\"subjectId\":\"apple-subject\",\"identityToken\":\"identity-token\",\"authorizationCode\":\"authorization-code\",\"state\":\"backend-state\"}";

            var parsed = AppleAuthenticationProtocol.TryParseNativeResponse(
                Encoding.UTF8.GetBytes(payload),
                out var response);

            Assert.That(parsed, Is.True);
            Assert.That(response.Status, Is.EqualTo(AppleNativeResponseStatus.Succeeded));
            Assert.That(response.RequestId, Is.EqualTo(RequestId));
            Assert.That(response.SubjectId, Is.EqualTo("apple-subject"));
            Assert.That(response.State, Is.EqualTo("backend-state"));
        }

        [Test]
        public void TryParseNativeResponse_UnexpectedField_BecomesProtocolFailureWithoutTokenUse()
        {
            const string payload = "{\"schemaVersion\":1,\"requestId\":\"0123456789abcdef0123456789abcdef\",\"status\":\"failed\",\"failureCode\":10,\"unexpected\":\"ignored-never\"}";

            var parsed = AppleAuthenticationProtocol.TryParseNativeResponse(
                Encoding.UTF8.GetBytes(payload),
                out var response);

            Assert.That(parsed, Is.True);
            Assert.That(response.Status, Is.EqualTo(AppleNativeResponseStatus.ProtocolFailure));
            Assert.That(response.RequestId, Is.EqualTo(RequestId));
            Assert.That(response.IdentityToken, Is.Empty);
            Assert.That(response.AuthorizationCode, Is.Empty);
        }

        [Test]
        public void TryParseNativeResponse_DuplicateField_IsRejected()
        {
            const string payload = "{\"schemaVersion\":1,\"schemaVersion\":1,\"requestId\":\"0123456789abcdef0123456789abcdef\",\"status\":\"cancelled\"}";

            Assert.That(
                AppleAuthenticationProtocol.TryParseNativeResponse(
                    Encoding.UTF8.GetBytes(payload),
                    out _),
                Is.False);
        }

        [Test]
        public void TransactionGate_CancellationBeforeNativeStart_CancelsWhenStartArrivesAndCompletesOnce()
        {
            var gate = new AppleAuthorizationTransactionGate();

            Assert.That(gate.RequestCancellation(out var cancelNative), Is.True);
            Assert.That(cancelNative, Is.False);
            Assert.That(gate.MarkNativeStarted(), Is.True);
            Assert.That(gate.TryComplete(), Is.True);
            Assert.That(gate.TryComplete(), Is.False);
            Assert.That(gate.IsTerminal, Is.True);
        }

        [Test]
        public void CreateRequestPayload_EscapesOpaqueStateWithoutChangingItsValue()
        {
            const string state = "server-\\\"state";
            var payload = AppleAuthenticationProtocol.CreateRequestPayload(
                RequestId,
                "nonce-value",
                state,
                true,
                false);

            Assert.That(AppleJsonObjectReader.TryReadObject(payload, out var values), Is.True);
            Assert.That(values["state"].StringValue, Is.EqualTo(state));
            Assert.That(values["requestEmail"].BooleanValue, Is.True);
            Assert.That(values["requestFullName"].BooleanValue, Is.False);
        }

        [Test]
        public void CreateRequestPayload_UnpairedSurrogate_IsRejectedBeforeNativeBoundary()
        {
            Assert.Throws<ArgumentException>(() => AppleAuthenticationProtocol.CreateRequestPayload(
                RequestId,
                "nonce-value",
                "\uD800",
                false,
                false));
        }

        [Test]
        public void TryParseNativeResponse_OverlengthPayload_IsRejectedBeforeDecoding()
        {
            var payload = new byte[AppleAuthenticationProtocol.MaximumResponsePayloadBytes + 1];

            Assert.That(
                AppleAuthenticationProtocol.TryParseNativeResponse(payload, out _),
                Is.False);
        }
    }
}
