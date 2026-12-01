// A C# port of LZHAM (lzham_alpha), MIT licensed; see LICENSE.txt in this folder.

using System;

namespace Compression.Lzham;

internal sealed class LzhamLzBase
{
	public uint DictionarySizeLog2 { get; private set; }
	public uint DictionarySize { get; private set; }
	public uint NumLzxSlots { get; private set; }
	public uint[] PositionBase { get; } = new uint[LzhamConstants.LzxMaxPositionSlots];
	public uint[] PositionExtraMask { get; } = new uint[LzhamConstants.LzxMaxPositionSlots];
	public byte[] PositionExtraBits { get; } = new byte[LzhamConstants.LzxMaxPositionSlots];

	public void Initialize( int dictSizeLog2 )
	{
		DictionarySizeLog2 = (uint)dictSizeLog2;
		DictionarySize = 1u << dictSizeLog2;

		int extra = 0;
		for ( int i = 0; i < LzhamConstants.LzxMaxPositionSlots; i += 2 )
		{
			PositionExtraBits[i] = (byte)extra;
			PositionExtraBits[i + 1] = (byte)extra;
			if ( i != 0 && extra < 25 )
				extra++;
		}

		int baseValue = 0;
		for ( int i = 0; i < LzhamConstants.LzxMaxPositionSlots; i++ )
		{
			PositionBase[i] = (uint)baseValue;
			PositionExtraMask[i] = (1u << PositionExtraBits[i]) - 1;
			baseValue += 1 << PositionExtraBits[i];
		}

		uint largestDist = DictionarySize - 1;
		NumLzxSlots = 0;
		for ( int i = 0; i < LzhamConstants.LzxMaxPositionSlots; i++ )
		{
			uint baseDist = PositionBase[i];
			uint limit = baseDist + (1u << PositionExtraBits[i]);
			if ( largestDist >= baseDist && largestDist < limit )
			{
				NumLzxSlots = (uint)(i + 1);
				break;
			}
		}

		if ( NumLzxSlots == 0 )
			throw new InvalidOperationException( "Failed to initialize LZHAM position slots." );
	}
}
