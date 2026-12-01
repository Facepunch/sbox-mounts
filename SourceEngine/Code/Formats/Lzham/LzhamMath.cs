// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

internal static class LzhamMath
{
	public static bool IsPowerOfTwo(uint value) => value != 0 && (value & (value - 1)) == 0;

	public static bool IsPowerOfTwo(ulong value) => value != 0 && (value & (value - 1)) == 0;

	public static uint NextPow2(uint value)
	{
		value--;
		value |= value >> 1;
		value |= value >> 2;
		value |= value >> 4;
		value |= value >> 8;
		value |= value >> 16;
		return value + 1;
	}

	public static ulong NextPow2(ulong value)
	{
		value--;
		value |= value >> 1;
		value |= value >> 2;
		value |= value >> 4;
		value |= value >> 8;
		value |= value >> 16;
		value |= value >> 32;
		return value + 1;
	}

	public static uint FloorLog2(uint value)
	{
		uint result = 0;
		while (value > 1)
		{
			value >>= 1;
			result++;
		}

		return result;
	}

	public static uint CeilLog2(uint value)
	{
		var floor = FloorLog2(value);
		if (floor != sizeof(uint) * 8 && value > (1u << (int)floor))
			floor++;
		return floor;
	}

	public static uint TotalBits(uint value)
	{
		if (value == 0)
			return 0;

		return (uint)(32 - int.LeadingZeroCount((int)value));
	}

	public static T Clamp<T>(T value, T low, T high) where T : IComparable<T>
	{
		if (value.CompareTo(low) < 0) return low;
		if (value.CompareTo(high) > 0) return high;
		return value;
	}

	public static T Min<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b) <= 0 ? a : b;

	public static T Max<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b) >= 0 ? a : b;
}
