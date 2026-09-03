using System;
using System.Collections.Generic;

namespace TGF.Game.Contracts
{
    public enum AuthenticationCredentialKind
    {
        Unknown = 0,
        IdentityToken = 1,
        AuthorizationCode = 2,
        ServerAuthorizationCode = 3,
    }

    /// <summary>
    /// 第三方认证请求。Nonce 与 State 均为调用方生成的短生命周期不透明值。
    /// </summary>
    public sealed class AuthenticationRequest
    {
        public const int MaximumOpaqueValueLength = 2048;
        public const int MaximumCorrelationIdLength = 256;

        public AuthenticationRequest(SdkProviderId providerId)
            : this(providerId, string.Empty, string.Empty, string.Empty)
        {
        }

        public AuthenticationRequest(
            SdkProviderId providerId,
            string nonce,
            string state,
            string correlationId)
        {
            if (!providerId.IsValid)
            {
                throw new ArgumentException("认证 provider 标识不能为空。", nameof(providerId));
            }

            ProviderId = providerId;
            Nonce = ValidateOptionalOpaqueValue(
                nonce,
                MaximumOpaqueValueLength,
                nameof(nonce));
            State = ValidateOptionalOpaqueValue(
                state,
                MaximumOpaqueValueLength,
                nameof(state));
            CorrelationId = ValidateOptionalOpaqueValue(
                correlationId,
                MaximumCorrelationIdLength,
                nameof(correlationId));
        }

        public SdkProviderId ProviderId { get; }

        public string Nonce { get; }

        public string State { get; }

        public string CorrelationId { get; }

        private static string ValidateOptionalOpaqueValue(
            string value,
            int maximumLength,
            string parameterName)
        {
            value = value ?? string.Empty;
            if (value.Length > maximumLength
                || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new ArgumentException(
                    $"不透明认证值不得超过 {maximumLength} 位，且不能包含换行或空字符。",
                    parameterName);
            }

            return value;
        }
    }

    /// <summary>
    /// 供后端验签使用的短生命周期凭据。字符串表示永远不会输出凭据正文。
    /// </summary>
    public sealed class AuthenticationCredential
    {
        public const int MaximumValueLength = 32768;
        private readonly string value;

        public AuthenticationCredential(AuthenticationCredentialKind kind, string value)
        {
            if (!Enum.IsDefined(typeof(AuthenticationCredentialKind), kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "未知认证凭据类型。");
            }

            if (kind == AuthenticationCredentialKind.Unknown)
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "认证凭据类型不能为 Unknown。");
            }

            if (string.IsNullOrEmpty(value) || value.Length > MaximumValueLength)
            {
                throw new ArgumentException(
                    $"认证凭据必须为 1 至 {MaximumValueLength} 位。",
                    nameof(value));
            }

            Kind = kind;
            this.value = value;
        }

        public AuthenticationCredentialKind Kind { get; }

        public int Length => value.Length;

        /// <summary>
        /// 仅在立即发送给受信后端时复制凭据；调用方不得缓存、记录或写入异常文本。
        /// </summary>
        public string CopyValue()
        {
            return value;
        }

        public override string ToString()
        {
            return $"AuthenticationCredential({Kind}, [REDACTED])";
        }
    }

    public sealed class AuthenticationResult
    {
        private static readonly IReadOnlyList<AuthenticationCredential> EmptyCredentials =
            Array.AsReadOnly(Array.Empty<AuthenticationCredential>());

        private AuthenticationResult(
            bool succeeded,
            SdkProviderId providerId,
            string subjectId,
            IReadOnlyList<AuthenticationCredential> credentials,
            FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            ProviderId = providerId;
            SubjectId = subjectId;
            Credentials = credentials;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public SdkProviderId ProviderId { get; }

        public string SubjectId { get; }

        public IReadOnlyList<AuthenticationCredential> Credentials { get; }

        public FrameworkFailure? Failure { get; }

        public static AuthenticationResult Success(
            SdkProviderId providerId,
            string subjectId,
            IEnumerable<AuthenticationCredential> credentials)
        {
            if (!providerId.IsValid)
            {
                throw new ArgumentException("认证 provider 标识不能为空。", nameof(providerId));
            }

            if (string.IsNullOrWhiteSpace(subjectId))
            {
                throw new ArgumentException("认证主体标识不能为空。", nameof(subjectId));
            }

            if (credentials == null)
            {
                throw new ArgumentNullException(nameof(credentials));
            }

            var snapshot = new List<AuthenticationCredential>();
            var kinds = new HashSet<AuthenticationCredentialKind>();
            foreach (var credential in credentials)
            {
                if (credential == null)
                {
                    throw new ArgumentException("认证凭据集合不能包含空项。", nameof(credentials));
                }

                if (!kinds.Add(credential.Kind))
                {
                    throw new ArgumentException("认证凭据类型不能重复。", nameof(credentials));
                }

                snapshot.Add(credential);
            }

            if (snapshot.Count == 0)
            {
                throw new ArgumentException("认证成功必须至少包含一个后端验签凭据。", nameof(credentials));
            }

            return new AuthenticationResult(
                true,
                providerId,
                subjectId,
                Array.AsReadOnly(snapshot.ToArray()),
                null);
        }

        public static AuthenticationResult Failed(
            SdkProviderId providerId,
            FrameworkFailure failure)
        {
            if (!providerId.IsValid)
            {
                throw new ArgumentException("认证 provider 标识不能为空。", nameof(providerId));
            }

            ValidateFailure(failure, nameof(failure));
            return new AuthenticationResult(
                false,
                providerId,
                string.Empty,
                EmptyCredentials,
                failure);
        }

        private static void ValidateFailure(FrameworkFailure failure, string parameterName)
        {
            if (failure.Category != FrameworkErrorCategory.ThirdPartySdk
                || failure.Code == FrameworkErrorCode.None)
            {
                throw new ArgumentException("认证失败结果必须携带 ThirdPartySdk 稳定失败。", parameterName);
            }
        }
    }
}
