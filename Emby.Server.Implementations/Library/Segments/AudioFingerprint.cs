using System;
using System.Numerics;

namespace Emby.Server.Implementations.Library.Segments;

/// <summary>
/// A compact fingerprint of some audio: one 32 bit hash for every tenth of a second, built from how the energy of 33 bands
/// between 300 and 3300 Hz changes from one moment to the next (the method of Haitsma and Kalker). The same music gives
/// nearly the same hashes whatever the volume, the encoder or the dialogue over it, which is what lets two episodes be
/// compared without knowing anything about their content.
/// </summary>
internal sealed class AudioFingerprint
{
    /// <summary>
    /// The sample rate the audio has to be decoded to.
    /// </summary>
    public const int SampleRate = 8000;

    /// <summary>
    /// The number of samples between two hashes.
    /// </summary>
    public const int Hop = 800;

    /// <summary>
    /// The seconds between two hashes.
    /// </summary>
    public const double SecondsPerHash = (double)Hop / SampleRate;

    private const int FrameSize = 2048;
    private const int Bands = 33;
    private const double LowFrequency = 300;
    private const double HighFrequency = 3300;

    // Quieter than this (out of 32768) counts as silence, and silence matches silence, which says nothing
    private const double SilenceRms = 40;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioFingerprint"/> class.
    /// </summary>
    /// <param name="hashes">The hashes.</param>
    /// <param name="valid">For each hash, whether there was sound to build it from.</param>
    public AudioFingerprint(uint[] hashes, bool[] valid)
    {
        Hashes = hashes;
        Valid = valid;
    }

    /// <summary>
    /// Gets the hashes.
    /// </summary>
    public uint[] Hashes { get; }

    /// <summary>
    /// Gets a value for each hash telling whether there was sound to build it from.
    /// </summary>
    public bool[] Valid { get; }

    /// <summary>
    /// Builds the fingerprint of some audio.
    /// </summary>
    /// <param name="samples">Mono 16 bit samples at <see cref="SampleRate"/>.</param>
    /// <returns>The fingerprint; empty when there is less than a moment of audio.</returns>
    public static AudioFingerprint Create(ReadOnlySpan<short> samples)
    {
        var frames = samples.Length < FrameSize ? 0 : ((samples.Length - FrameSize) / Hop) + 1;
        if (frames < 2)
        {
            return new AudioFingerprint([], []);
        }

        var edges = new int[Bands + 1];
        for (var i = 0; i <= Bands; i++)
        {
            var frequency = LowFrequency * Math.Pow(HighFrequency / LowFrequency, (double)i / Bands);
            edges[i] = (int)Math.Round(frequency * FrameSize / SampleRate);
        }

        var window = new double[FrameSize];
        for (var i = 0; i < FrameSize; i++)
        {
            window[i] = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / (FrameSize - 1)));
        }

        var real = new double[FrameSize];
        var imaginary = new double[FrameSize];
        var energy = new double[frames][];
        var loud = new bool[frames];

        for (var f = 0; f < frames; f++)
        {
            var offset = f * Hop;
            double sum = 0;
            for (var i = 0; i < FrameSize; i++)
            {
                double sample = samples[offset + i];
                sum += sample * sample;
                real[i] = sample * window[i];
                imaginary[i] = 0;
            }

            loud[f] = Math.Sqrt(sum / FrameSize) > SilenceRms;
            Fft(real, imaginary);

            var bands = new double[Bands];
            for (var b = 0; b < Bands; b++)
            {
                double band = 0;
                for (var k = edges[b]; k < Math.Max(edges[b + 1], edges[b] + 1); k++)
                {
                    band += (real[k] * real[k]) + (imaginary[k] * imaginary[k]);
                }

                bands[b] = band;
            }

            energy[f] = bands;
        }

        // The first frame has nothing to be compared with, so the hashes start at the second one
        var hashes = new uint[frames - 1];
        var valid = new bool[frames - 1];
        for (var f = 1; f < frames; f++)
        {
            uint hash = 0;
            for (var b = 0; b < 32; b++)
            {
                var now = energy[f][b] - energy[f][b + 1];
                var before = energy[f - 1][b] - energy[f - 1][b + 1];
                if (now - before > 0)
                {
                    hash |= 1u << b;
                }
            }

            hashes[f - 1] = hash;
            valid[f - 1] = loud[f] && loud[f - 1];
        }

        return new AudioFingerprint(hashes, valid);
    }

    /// <summary>
    /// Counts the bits in which two hashes differ.
    /// </summary>
    /// <param name="a">The first hash.</param>
    /// <param name="b">The second hash.</param>
    /// <returns>The number of different bits.</returns>
    public static int BitDifference(uint a, uint b) => BitOperations.PopCount(a ^ b);

    // In-place radix-2 FFT; the length is a power of two
    private static void Fft(double[] real, double[] imaginary)
    {
        var n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
        }

        for (var length = 2; length <= n; length <<= 1)
        {
            var angle = -2 * Math.PI / length;
            var stepReal = Math.Cos(angle);
            var stepImaginary = Math.Sin(angle);
            for (var start = 0; start < n; start += length)
            {
                double wReal = 1;
                double wImaginary = 0;
                for (var k = 0; k < length / 2; k++)
                {
                    var even = start + k;
                    var odd = even + (length / 2);
                    var tReal = (real[odd] * wReal) - (imaginary[odd] * wImaginary);
                    var tImaginary = (real[odd] * wImaginary) + (imaginary[odd] * wReal);
                    real[odd] = real[even] - tReal;
                    imaginary[odd] = imaginary[even] - tImaginary;
                    real[even] += tReal;
                    imaginary[even] += tImaginary;
                    var next = (wReal * stepReal) - (wImaginary * stepImaginary);
                    wImaginary = (wReal * stepImaginary) + (wImaginary * stepReal);
                    wReal = next;
                }
            }
        }
    }
}
