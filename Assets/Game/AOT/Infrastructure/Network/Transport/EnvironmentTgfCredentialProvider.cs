using System;
using System.Threading;
using System.Threading.Tasks;
using TGF.Game.Network.Contracts;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// 本地联调凭据只从当前进程环境读取，不读取项目文件，也不输出真实值。
    /// </summary>
    public sealed class EnvironmentTgfCredentialProvider : ITgfCredentialProvider
    {
        public const string DefaultUserIdVariable = "TGF_STAGE6_USER_ID";
        public const string DefaultLoginTokenVariable = "TGF_STAGE6_LOGIN_TOKEN";

        private readonly string userIdVariable;
        private readonly string loginTokenVariable;

        public EnvironmentTgfCredentialProvider(
            string userIdVariable = DefaultUserIdVariable,
            string loginTokenVariable = DefaultLoginTokenVariable)
        {
            this.userIdVariable = string.IsNullOrWhiteSpace(userIdVariable)
                ? throw new ArgumentException("用户标识环境变量名不能为空。", nameof(userIdVariable))
                : userIdVariable;
            this.loginTokenVariable = string.IsNullOrWhiteSpace(loginTokenVariable)
                ? throw new ArgumentException("登录令牌环境变量名不能为空。", nameof(loginTokenVariable))
                : loginTokenVariable;
        }

        public Task<TgfCredential> AcquireAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var userId = Environment.GetEnvironmentVariable(userIdVariable, EnvironmentVariableTarget.Process);
            var token = Environment.GetEnvironmentVariable(loginTokenVariable, EnvironmentVariableTarget.Process);
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException("当前进程未提供完整的 TGF 本地联调凭据。未读取任何项目文件。");
            }

            return Task.FromResult(new TgfCredential(userId, token));
        }

        public static bool HasCompleteProcessConfiguration()
        {
            return !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
                       DefaultUserIdVariable,
                       EnvironmentVariableTarget.Process))
                && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
                    DefaultLoginTokenVariable,
                    EnvironmentVariableTarget.Process));
        }
    }
}
