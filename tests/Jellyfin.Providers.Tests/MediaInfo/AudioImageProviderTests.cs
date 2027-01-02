using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Providers.MediaInfo;
using Moq;
using Xunit;

namespace Jellyfin.Providers.Tests.MediaInfo
{
    public sealed class AudioImageProviderTests : IDisposable
    {
        private readonly string _tempDir;

        public AudioImageProviderTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "solfin-audio-image-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }

        [Fact]
        public async Task GetImage_NoEmbeddedImageWithAudioStream_GeneratesWaveform()
        {
            var audioId = Guid.NewGuid();
            var audio = new Audio { Id = audioId, Path = Path.Combine(_tempDir, "track.mp3") };
            var tempWaveform = Path.Combine(_tempDir, "temp-wave.jpg");
            await File.WriteAllBytesAsync(tempWaveform, [1, 2, 3], TestContext.Current.CancellationToken);

            var mediaSourceManager = new Mock<IMediaSourceManager>();
            mediaSourceManager
                .Setup(m => m.GetMediaStreams(It.Is<MediaStreamQuery>(q => q.ItemId.Equals(audioId) && q.Type == MediaStreamType.EmbeddedImage)))
                .Returns(Array.Empty<MediaStream>());
            mediaSourceManager
                .Setup(m => m.GetMediaStreams(It.Is<MediaStreamQuery>(q => q.ItemId.Equals(audioId) && q.Type == MediaStreamType.Audio)))
                .Returns(new List<MediaStream> { new() { Type = MediaStreamType.Audio, Index = 0 } });

            var mediaEncoder = new Mock<IMediaEncoder>(MockBehavior.Strict);
            mediaEncoder
                .Setup(e => e.ExtractAudioWaveform(audio.Path, It.IsAny<CancellationToken>()))
                .ReturnsAsync(tempWaveform);

            var provider = CreateProvider(mediaSourceManager.Object, mediaEncoder.Object);

            var result = await provider.GetImage(audio, ImageType.Primary, CancellationToken.None);

            Assert.True(result.HasImage);
            Assert.NotNull(result.Path);
            Assert.EndsWith("-waveform.jpg", result.Path, StringComparison.Ordinal);
            Assert.True(File.Exists(result.Path));
            mediaEncoder.Verify(e => e.ExtractAudioWaveform(audio.Path, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task GetImage_WithEmbeddedImage_ExtractsEmbeddedArtInsteadOfWaveform()
        {
            var audioId = Guid.NewGuid();
            var audio = new Audio { Id = audioId, Path = Path.Combine(_tempDir, "track.flac") };
            var tempCover = Path.Combine(_tempDir, "temp-cover.jpg");
            await File.WriteAllBytesAsync(tempCover, [4, 5, 6], TestContext.Current.CancellationToken);

            var mediaSourceManager = new Mock<IMediaSourceManager>();
            mediaSourceManager
                .Setup(m => m.GetMediaStreams(It.Is<MediaStreamQuery>(q => q.ItemId.Equals(audioId) && q.Type == MediaStreamType.EmbeddedImage)))
                .Returns(new List<MediaStream> { new() { Type = MediaStreamType.EmbeddedImage, Index = 1, Comment = "Front Cover" } });

            var mediaEncoder = new Mock<IMediaEncoder>(MockBehavior.Strict);
            mediaEncoder
                .Setup(e => e.ExtractAudioImage(audio.Path, 1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(tempCover);

            var provider = CreateProvider(mediaSourceManager.Object, mediaEncoder.Object);

            var result = await provider.GetImage(audio, ImageType.Primary, CancellationToken.None);

            Assert.True(result.HasImage);
            Assert.NotNull(result.Path);
            Assert.DoesNotContain("-waveform.jpg", result.Path, StringComparison.Ordinal);
            Assert.True(File.Exists(result.Path));
            mediaEncoder.Verify(e => e.ExtractAudioImage(audio.Path, 1, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task GetImage_NoEmbeddedImageAndNoAudioStream_ReturnsNoImage()
        {
            var audioId = Guid.NewGuid();
            var audio = new Audio { Id = audioId, Path = Path.Combine(_tempDir, "empty.mp3") };

            var mediaSourceManager = new Mock<IMediaSourceManager>();
            mediaSourceManager
                .Setup(m => m.GetMediaStreams(It.IsAny<MediaStreamQuery>()))
                .Returns(Array.Empty<MediaStream>());

            var mediaEncoder = new Mock<IMediaEncoder>(MockBehavior.Strict);
            var provider = CreateProvider(mediaSourceManager.Object, mediaEncoder.Object);

            var result = await provider.GetImage(audio, ImageType.Primary, CancellationToken.None);

            Assert.False(result.HasImage);
        }

        [Fact]
        public async Task GetImage_WaveformExtractionFails_ReturnsNoImage()
        {
            var audioId = Guid.NewGuid();
            var audio = new Audio { Id = audioId, Path = Path.Combine(_tempDir, "broken.mp3") };

            var mediaSourceManager = new Mock<IMediaSourceManager>();
            mediaSourceManager
                .Setup(m => m.GetMediaStreams(It.Is<MediaStreamQuery>(q => q.ItemId.Equals(audioId) && q.Type == MediaStreamType.EmbeddedImage)))
                .Returns(Array.Empty<MediaStream>());
            mediaSourceManager
                .Setup(m => m.GetMediaStreams(It.Is<MediaStreamQuery>(q => q.ItemId.Equals(audioId) && q.Type == MediaStreamType.Audio)))
                .Returns(new List<MediaStream> { new() { Type = MediaStreamType.Audio, Index = 0 } });

            var mediaEncoder = new Mock<IMediaEncoder>(MockBehavior.Strict);
            mediaEncoder
                .Setup(e => e.ExtractAudioWaveform(audio.Path, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("ffmpeg failed"));

            var provider = CreateProvider(mediaSourceManager.Object, mediaEncoder.Object);

            var result = await provider.GetImage(audio, ImageType.Primary, CancellationToken.None);

            Assert.False(result.HasImage);
        }

        private AudioImageProvider CreateProvider(IMediaSourceManager mediaSourceManager, IMediaEncoder mediaEncoder)
        {
            var appPaths = new Mock<IServerApplicationPaths>();
            appPaths.SetupGet(p => p.CachePath).Returns(_tempDir);

            var config = new Mock<IServerConfigurationManager>();
            config.SetupGet(c => c.ApplicationPaths).Returns(appPaths.Object);

            return new AudioImageProvider(mediaSourceManager, mediaEncoder, config.Object, Mock.Of<IFileSystem>());
        }
    }
}
