using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TGF.Game.Audio;
using TGF.Game.Editor.Stage4;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace TGF.Game.Tests.EditMode.Stage4
{
    public sealed class AudioMixerAssetEditModeTests
    {
        private const string TestFolderPrefix =
            "Assets/Game/Tests/EditMode/Stage4/AudioMixerTest_";

        private string testFolder;
        private string mixerPath;

        [SetUp]
        public void SetUp()
        {
            testFolder = TestFolderPrefix + Guid.NewGuid().ToString("N");
            mixerPath = testFolder + "/FrameworkAudioMixer.mixer";
        }

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.IsValidFolder(testFolder))
            {
                AssetDatabase.DeleteAsset(testFolder);
            }
        }

        [Test]
        public void 合规Mixer重复生成应保持GUID依赖哈希和序列化字节不变()
        {
            AudioMixer first = Stage4AudioMixerAssetUtility.EnsureConfigured(mixerPath);
            Stage4AudioMixerAssetUtility.ValidateOrThrow(first);
            string firstGuid = AssetDatabase.AssetPathToGUID(mixerPath);
            Hash128 firstDependencyHash = AssetDatabase.GetAssetDependencyHash(mixerPath);
            byte[] firstAssetBytes = File.ReadAllBytes(ToAbsolutePath(mixerPath));
            byte[] firstMetaBytes = File.ReadAllBytes(ToAbsolutePath(mixerPath + ".meta"));

            AudioMixer second = Stage4AudioMixerAssetUtility.EnsureConfigured(mixerPath);
            Stage4AudioMixerAssetUtility.ValidateOrThrow(second);

            Assert.That(AssetDatabase.AssetPathToGUID(mixerPath), Is.EqualTo(firstGuid));
            Assert.That(AssetDatabase.GetAssetDependencyHash(mixerPath), Is.EqualTo(firstDependencyHash));
            CollectionAssert.AreEqual(firstAssetBytes, File.ReadAllBytes(ToAbsolutePath(mixerPath)));
            CollectionAssert.AreEqual(firstMetaBytes, File.ReadAllBytes(ToAbsolutePath(mixerPath + ".meta")));
        }

        [Test]
        public void Mixer缺少Voice总线时验证器必须失败关闭()
        {
            AudioMixer mixer = Stage4AudioMixerAssetUtility.EnsureConfigured(mixerPath);
            AudioMixerGroup voice = mixer.FindMatchingGroups(
                    FrameworkAudioMixerContract.VoiceGroupName)
                .Single(group => string.Equals(
                    group.name,
                    FrameworkAudioMixerContract.VoiceGroupName,
                    StringComparison.Ordinal));
            voice.name = "BrokenVoice";
            EditorUtility.SetDirty(voice);
            AssetDatabase.SaveAssets();

            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
                Stage4AudioMixerAssetUtility.ValidateOrThrow(mixer));
            StringAssert.Contains("五总线", exception.Message);
        }

        private static string ToAbsolutePath(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
