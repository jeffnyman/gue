namespace Gue.ZVision.Sound;

/// <summary>ScummVM's volumeScaling: how a script's volume from 0 to 100 becomes the mixer's.</summary>
internal enum VolumeScaling
{
    Linear,
    PowerLaw,
    Parabolic,
    Cubic,
    Quartic,
    LogPower,
    LogAmplitude,
}

/// <summary>
/// Port of ScummVM's <c>VolumeManager</c> (<c>sound/volume_manager.cpp</c>): the scripts' volumes
/// (0 to 100) mapped to the mixer's (0 to 255) by a curve, a power law for Nemesis and a
/// logarithmic one for Grand Inquisitor, and for a sound with a direction, the few decibels the
/// ear takes off a sound from behind.
/// </summary>
internal sealed class VolumeManager(VolumeScaling mode)
{
    // Z-Vision scripts use a volume scale of 0 to 100; ScummVM's is 0 to 255
    private const int ScriptScale = 100;

    // power law with exponent 1.5
    private static readonly byte[] PowerLaw =
    [
          0,   0,   0,   0,   1,   1,   1,   1,   1,   2,   2,   2,   3,   3,   3,   4,
          4,   4,   5,   5,   6,   6,   6,   7,   7,   8,   8,   9,   9,  10,  10,  11,
         11,  12,  12,  13,  14,  14,  15,  15,  16,  16,  17,  18,  18,  19,  20,  20,
         21,  21,  22,  23,  23,  24,  25,  26,  26,  27,  28,  28,  29,  30,  31,  31,
         32,  33,  34,  34,  35,  36,  37,  37,  38,  39,  40,  41,  41,  42,  43,  44,
         45,  46,  46,  47,  48,  49,  50,  51,  52,  53,  53,  54,  55,  56,  57,  58,
         59,  60,  61,  62,  63,  64,  65,  65,  66,  67,  68,  69,  70,  71,  72,  73,
         74,  75,  76,  77,  78,  79,  80,  81,  82,  83,  84,  85,  86,  88,  89,  90,
         91,  92,  93,  94,  95,  96,  97,  98,  99, 100, 102, 103, 104, 105, 106, 107,
        108, 109, 110, 112, 113, 114, 115, 116, 117, 119, 120, 121, 122, 123, 124, 126,
        127, 128, 129, 130, 132, 133, 134, 135, 136, 138, 139, 140, 141, 142, 144, 145,
        146, 147, 149, 150, 151, 152, 154, 155, 156, 158, 159, 160, 161, 163, 164, 165,
        167, 168, 169, 171, 172, 173, 174, 176, 177, 178, 180, 181, 182, 184, 185, 187,
        188, 189, 191, 192, 193, 195, 196, 197, 199, 200, 202, 203, 204, 206, 207, 209,
        210, 211, 213, 214, 216, 217, 218, 220, 221, 223, 224, 226, 227, 228, 230, 231,
        233, 234, 236, 237, 239, 240, 242, 243, 245, 246, 248, 249, 251, 252, 254, 255,
    ];

    private static readonly byte[] LogPower =
    [
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   1,   1,   1,
          1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,
          1,   2,   2,   2,   2,   2,   2,   2,   2,   2,   2,   3,   3,   3,   3,   3,
          3,   4,   4,   4,   4,   5,   5,   5,   5,   6,   6,   6,   7,   7,   7,   8,
          8,   9,   9,  10,  10,  11,  11,  12,  13,  13,  14,  15,  16,  17,  18,  19,
         20,  21,  22,  23,  24,  26,  27,  29,  30,  32,  34,  36,  38,  40,  42,  45,
         47,  50,  52,  55,  58,  62,  65,  69,  73,  77,  81,  86,  90,  96, 101, 107,
        113, 119, 126, 133, 140, 148, 156, 165, 174, 184, 194, 205, 217, 229, 241, 255,
    ];

    // the 2 among the 12s and 13s is in ScummVM's table too
    private static readonly byte[] LogAmplitude =
    [
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,
          0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   0,   1,   1,   1,   1,   1,
          1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,
          1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,   1,
          1,   1,   1,   2,   2,   2,   2,   2,   2,   2,   2,   2,   2,   2,   2,   2,
          2,   2,   2,   2,   2,   2,   3,   3,   3,   3,   3,   3,   3,   3,   3,   3,
          3,   3,   4,   4,   4,   4,   4,   4,   4,   4,   4,   5,   5,   5,   5,   5,
          5,   5,   5,   6,   6,   6,   6,   6,   6,   7,   7,   7,   7,   7,   8,   8,
          8,   8,   8,   9,   9,   9,   9,  10,  10,  10,  10,  11,  11,  11,  12,  12,
          2,  13,  13,  13,  14,  14,  15,  15,  15,  16,  16,  17,  17,  18,  18,  19,
         19,  20,  20,  21,  21,  22,  23,  23,  24,  24,  25,  26,  27,  27,  28,  29,
         30,  30,  31,  32,  33,  34,  35,  36,  37,  38,  39,  40,  41,  42,  43,  45,
         46,  47,  48,  50,  51,  52,  54,  55,  57,  58,  60,  62,  63,  65,  67,  69,
         71,  73,  75,  77,  79,  81,  83,  86,  88,  90,  93,  96,  98, 101, 104, 107,
        110, 113, 116, 119, 122, 126, 129, 133, 136, 140, 144, 148, 152, 156, 160, 165,
        169, 174, 179, 184, 189, 194, 200, 205, 211, 217, 222, 229, 235, 241, 248, 255,
    ];

    // a sound's level as it circles from ahead (0 degrees) to behind (180), down 5 dB at the back
    private static readonly byte[] DirectionalAmplitude =
    [
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 254, 254, 253,
        252, 251, 249, 248, 246, 245, 243, 241, 238, 236, 234, 231, 228, 226, 223, 220,
        217, 214, 211, 208, 204, 201, 198, 195, 191, 188, 185, 181, 178, 175, 171, 168,
        165, 162, 158, 155, 152, 149, 146, 143, 141, 138, 135, 132, 130, 127, 125, 122,
        120, 118, 116, 113, 111, 109, 108, 106, 104, 102, 101,  99,  98,  96,  95,  93,
         92,  91,  90,  89,  88,  87,  86,  85,  85,  84,  83,  83,  82,  82,  82,  81,
         81,  81,  81,  81,  81,
    ];

    public VolumeScaling Mode { get; set; } = mode;

    public byte Convert(int inputValue) => Convert(inputValue, Mode);

    /// <summary>The volume of a sound <paramref name="azimuthDegrees"/> round from straight ahead.</summary>
    public byte Convert(int inputValue, float azimuthDegrees, byte directionality = 255)
    {
        int index = (byte)Math.Abs(MathF.Round(Angle.Normalize(azimuthDegrees, -180f)));
        uint output = Convert(inputValue, Mode);
        uint directionalOutput = output * DirectionalAmplitude[index] * directionality;
        directionalOutput /= 0xFF;
        output *= (uint)(0xFF - directionality);
        output = (output + directionalOutput) / 0xFF;
        return (byte)output;
    }

    public static byte Convert(int inputValue, VolumeScaling mode)
    {
        // the scripts' volumes are bytes
        inputValue = (byte)inputValue;
        if (inputValue > ScriptScale)
        {
            inputValue = ScriptScale;
        }

        uint scaledInput = (uint)inputValue * 0xFF / ScriptScale;
        return mode switch
        {
            VolumeScaling.LogPower => LogPower[scaledInput],
            VolumeScaling.LogAmplitude => LogAmplitude[scaledInput],
            VolumeScaling.PowerLaw => PowerLaw[scaledInput],
            VolumeScaling.Parabolic => (byte)(scaledInput * scaledInput / 0xFF),
            VolumeScaling.Cubic => (byte)(scaledInput * scaledInput * scaledInput / 0xFE01),
            VolumeScaling.Quartic => (byte)(scaledInput * scaledInput * (scaledInput * scaledInput) / 0xFD02FF),
            _ => (byte)scaledInput,
        };
    }
}

/// <summary>The parts of ScummVM's <c>Math::Angle</c> the sound effects use: angles in degrees as floats.</summary>
internal static class Angle
{
    /// <summary>getDegrees(low): the angle brought into [low, low + 360).</summary>
    public static float Normalize(float degrees, float low)
    {
        if (degrees >= low + 360f || degrees < low)
        {
            float x = MathF.Floor((degrees - low) / 360f);
            degrees -= 360f * x;
        }

        return degrees;
    }

    /// <summary>getSine, with ScummVM's degree to radian constant.</summary>
    public static float Sine(float degrees) => MathF.Sin(degrees * (float)0.0174532925199433);
}
