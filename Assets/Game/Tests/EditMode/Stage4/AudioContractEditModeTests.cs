using System;
using System.Linq;
using NUnit.Framework;
using TGF.Game.Audio;
using TGF.Game.Contracts;

namespace TGF.Game.Tests.EditMode.Stage4
{
    public sealed class AudioContractEditModeTests
    {
        [Test]
        public void 音频总线应固定为Master根与四类播放总线()
        {
            AudioBus[] buses = (AudioBus[])Enum.GetValues(typeof(AudioBus));
            Assert.That(
                buses,
                Is.EqualTo(new[]
                {
                    AudioBus.Master,
                    AudioBus.Music,
                    AudioBus.Sfx,
                    AudioBus.Voice,
                    AudioBus.UI,
                }));
            Assert.That(
                buses.Select(FrameworkAudioMixerContract.GetGroupName).ToArray(),
                Is.EqualTo(new[] { "Master", "Music", "SFX", "Voice", "UI" }));
            Assert.That(
                buses.Select(FrameworkAudioMixerContract.GetVolumeParameter).ToArray(),
                Is.EqualTo(new[]
                {
                    "MasterVolume",
                    "MusicVolume",
                    "SFXVolume",
                    "VoiceVolume",
                    "UIVolume",
                }));
        }

        [Test]
        public void 播放请求应验证优先级与淡入淡出边界()
        {
            var request = new AudioPlayRequest(
                new AssetId("content:Audio/Test"),
                AudioBus.Sfx,
                0.75f,
                true,
                220,
                0.2f,
                0.4f,
                3);

            Assert.That(request.Priority, Is.EqualTo(220));
            Assert.That(request.FadeInSeconds, Is.EqualTo(0.2f));
            Assert.That(request.FadeOutSeconds, Is.EqualTo(0.4f));
            Assert.That(request.MaximumSimultaneousInstances, Is.EqualTo(3));
            Assert.Throws<ArgumentException>(() =>
                new AudioPlayRequest(default, AudioBus.Sfx, 1f, false));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new AudioPlayRequest(
                    new AssetId("content:Audio/Test"),
                    AudioBus.Sfx,
                    1f,
                    false,
                    256,
                    0f,
                    0f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new AudioPlayRequest(
                    new AssetId("content:Audio/Test"),
                    AudioBus.Sfx,
                    1f,
                    false,
                    1,
                    float.NaN,
                    0f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new AudioPlayRequest(
                    new AssetId("content:Audio/Test"),
                    AudioBus.Voice,
                    1f,
                    false,
                    1,
                    0f,
                    0f,
                    -1));
        }

        [Test]
        public void 线性音量转分贝应包含静音和单位增益边界()
        {
            Assert.That(UnityAudioMixerRuntime.LinearToDecibels(0f), Is.EqualTo(-80f));
            Assert.That(UnityAudioMixerRuntime.LinearToDecibels(1f), Is.EqualTo(0f).Within(0.0001f));
            Assert.That(
                UnityAudioMixerRuntime.LinearToDecibels(0.5f),
                Is.EqualTo(-6.0206f).Within(0.001f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                UnityAudioMixerRuntime.LinearToDecibels(float.PositiveInfinity));
        }

        [Test]
        public void 音频池配置应拒绝无效容量和总线上限()
        {
            var valid = new AudioServiceOptions(
                new AssetId(FrameworkAudioMixerContract.MixerAssetAddress),
                0,
                5,
                1,
                2,
                3,
                4,
                5);
            Assert.That(valid.GetBusVoiceLimit(AudioBus.Voice), Is.EqualTo(4));
            Assert.That(valid.GetBusVoiceLimit(AudioBus.Sfx), Is.EqualTo(3));

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new AudioServiceOptions(
                    new AssetId(FrameworkAudioMixerContract.MixerAssetAddress),
                    3,
                    2,
                    1,
                    1,
                    1,
                    1,
                    1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new AudioServiceOptions(
                    new AssetId(FrameworkAudioMixerContract.MixerAssetAddress),
                    0,
                    2,
                    1,
                    0,
                    1,
                    1,
                    1));
        }
    }
}
