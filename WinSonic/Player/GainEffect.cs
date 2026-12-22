using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Foundation.Collections;
using Windows.Media;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using WinRT;
using WinSonic.ViewModels;

namespace WinSonic.Player
{
    /// <summary>
    /// Plays songs louder or quieter for ReplayGain; MediaPlayer's own volume can't go above the original level.
    /// Windows creates it by name, once for each song that doesn't follow another without a gap. It finds it through
    /// Package.appxmanifest, WinRT.Host.dll, WinRT.Host.runtimeconfig.json and <see cref="WinRT.Module"/>.
    /// </summary>
    public sealed partial class GainEffect : IBasicAudioEffect
    {
        public const string ClassId = "WinSonic.Player.GainEffect";

        // Windows converts WAV and FLAC to the first rate, so that is the one most outputs run at.
        private static readonly uint[] SampleRates = [48000, 44100, 96000, 88200, 192000, 176400];
        private static readonly uint[] ChannelCounts = [2, 1, 6, 8];

        private static volatile GainLevels _levels = GainLevels.Unchanged;

        /// <summary>What to play at. Set by the player, and read here on Windows' audio threads.</summary>
        public static GainLevels Levels
        {
            get => _levels;
            set => _levels = value;
        }

        private readonly object _lock = new();
        private GainProcessor? _processor;
        private uint _channels = 2;
        private uint _sampleRate = 48000;
        private double _time;

        public bool UseInputFrameForOutput => false;

        public IReadOnlyList<AudioEncodingProperties> SupportedEncodingProperties =>
            ChannelCounts.SelectMany(channels => SampleRates.Select(rate => CreateFormat(rate, channels))).ToList();

        private static AudioEncodingProperties CreateFormat(uint sampleRate, uint channels)
        {
            var format = AudioEncodingProperties.CreatePcm(sampleRate, channels, 32);
            format.Subtype = MediaEncodingSubtypes.Float;
            return format;
        }

        public void SetEncodingProperties(AudioEncodingProperties encodingProperties)
        {
            lock (_lock)
            {
                _channels = encodingProperties.ChannelCount;
                _sampleRate = encodingProperties.SampleRate;
                _processor = new((int)_channels, (int)_sampleRate);
            }
            PlaybackLog.Write($"ReplayGain: {_sampleRate} Hz, {_channels} channels, {Levels}");
        }

        public unsafe void ProcessFrame(ProcessAudioFrameContext context)
        {
            using var input = context.InputFrame.LockBuffer(AudioBufferAccessMode.Read);
            using var output = context.OutputFrame.LockBuffer(AudioBufferAccessMode.Write);
            using var inputReference = input.CreateReference();
            using var outputReference = output.CreateReference();
            inputReference.As<IMemoryBufferByteAccess>().GetBuffer(out byte* from, out _);
            outputReference.As<IMemoryBufferByteAccess>().GetBuffer(out byte* to, out uint capacity);
            uint length = Math.Min(input.Length, capacity);
            new ReadOnlySpan<byte>(from, (int)length).CopyTo(new Span<byte>(to, (int)length));
            output.Length = length;

            lock (_lock)
            {
                double start = context.InputFrame.RelativeTime?.TotalSeconds ?? _time;
                var samples = new Span<float>(to, (int)(length / sizeof(float)));
                _processor?.Process(samples, start, Levels);
                _time = start + samples.Length / (double)(_channels * _sampleRate);
            }
        }

        /// <summary>Called when a song's stream ends, and for a seek.</summary>
        public void DiscardQueuedFrames()
        {
            lock (_lock)
            {
                _processor?.Discard(Levels);
            }
        }

        public void Close(MediaEffectClosedReason reason)
        {
            if (reason != MediaEffectClosedReason.Done)
            {
                PlaybackLog.Write($"ReplayGain: closed, {reason}");
            }
        }

        public void SetProperties(IPropertySet configuration)
        {
        }

        [ComImport]
        [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private unsafe interface IMemoryBufferByteAccess
        {
            void GetBuffer(out byte* buffer, out uint capacity);
        }
    }
}

namespace WinRT
{
    /// <summary>
    /// Where WinRT.Host.dll asks for the classes Windows wants to create; the name and signature are its own. CsWinRT can
    /// generate this, but then building needs an installed Windows SDK of exactly the version the app targets.
    /// </summary>
    public static class Module
    {
        private static readonly Guid ActivationFactoryId = new("00000035-0000-0000-C000-000000000046");

        public static IntPtr GetActivationFactory(string runtimeClassId)
        {
            if (runtimeClassId != WinSonic.Player.GainEffect.ClassId)
            {
                return IntPtr.Zero;
            }
            IntPtr factory = MarshalInspectable<object>.FromManaged(new GainEffectFactory());
            try
            {
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(factory, in ActivationFactoryId, out IntPtr result));
                return result;
            }
            finally
            {
                Marshal.Release(factory);
            }
        }

        private sealed partial class GainEffectFactory : Interop.IActivationFactory
        {
            public IntPtr ActivateInstance() => MarshalInspectable<object>.FromManaged(new WinSonic.Player.GainEffect());
        }
    }
}
