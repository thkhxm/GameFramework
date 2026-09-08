using System;
using System.Runtime.InteropServices;

namespace TGF.Game.SDK.Authentication.Apple
{
    /// <summary>
    /// iOS C ABI 桥的窄封装。所有异常都在此处归一，避免原生细节跨越 adapter 边界。
    /// </summary>
    internal static class AppleNativeBridge
    {
        internal enum StartResult
        {
            Started = 0,
            InvalidArgument = 1,
            Unsupported = 2,
            InvalidRequest = 3,
            Busy = 4,
            NativeFailure = 5,
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void NativeCompletion(IntPtr utf8Json, int utf8Length);

        public static bool IsSupported()
        {
            try
            {
                return TGFAppleSignIn_IsSupported() != 0;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        public static StartResult Begin(string requestJson, NativeCompletion completion)
        {
            try
            {
                return (StartResult)TGFAppleSignIn_Begin(requestJson, completion);
            }
            catch (DllNotFoundException)
            {
                return StartResult.NativeFailure;
            }
            catch (EntryPointNotFoundException)
            {
                return StartResult.NativeFailure;
            }
        }

        public static bool Cancel(string requestId)
        {
            try
            {
                return TGFAppleSignIn_Cancel(requestId) == 0;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        public static void Free(IntPtr utf8Json)
        {
            if (utf8Json == IntPtr.Zero)
            {
                return;
            }

            try
            {
                TGFAppleSignIn_Free(utf8Json);
            }
            catch (DllNotFoundException)
            {
                // 原生桥不可用时不能安全重试，调用方仍不得把该结果解释为成功。
            }
            catch (EntryPointNotFoundException)
            {
                // 原生桥 ABI 不完整时不能安全重试，调用方仍不得把该结果解释为成功。
            }
        }

        [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
        private static extern int TGFAppleSignIn_IsSupported();

        [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
        private static extern int TGFAppleSignIn_Begin(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson,
            NativeCompletion completion);

        [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
        private static extern int TGFAppleSignIn_Cancel(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string requestId);

        [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
        private static extern void TGFAppleSignIn_Free(IntPtr utf8Json);
    }
}
