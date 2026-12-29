using System;
using System.Globalization;

namespace StygianDps;

/// <summary>SI style numbers: space as thousands separator, comma as decimal mark.</summary>
static class Num
{
    static readonly NumberFormatInfo Si = new() { NumberGroupSeparator = " ", NumberDecimalSeparator = ",", NumberGroupSizes = new[] { 3 } };
    public static string Int(double v) => Math.Round(v).ToString("#,0", Si);
    public static string Dec(double v, int d = 1) => v.ToString("#,0." + new string('0', d), Si);
}
