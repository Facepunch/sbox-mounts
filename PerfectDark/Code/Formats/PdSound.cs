using System;
using System.Collections.Generic;
using System.IO;

namespace PerfectDark.Formats;

/// <summary>
/// Unpacks the N64's packed sample format. Samples come in frames of nine bytes: a byte giving a
/// scale (high four bits) and which predictor to use (low four), then sixteen four-bit samples in
/// two blocks of eight. A book holds, for each predictor, one vector of eight numbers per order;
/// they say how much of the earlier samples carries into each of the next eight.
///
/// This is the standard format of the console's audio library, described in its SDK documentation.
/// </summary>
public static class Vadpcm
{
	public const int FrameBytes = 9, FrameSamples = 16;

	public static short[] Decode( byte[] data, int offset, int length, short[] book, int order, int predictors )
	{
		if ( order < 1 || order > 8 || predictors < 1 || book.Length < order * predictors * 8 ) throw new InvalidDataException( "sample book is the wrong size" );
		if ( offset < 0 || length < 0 || offset + (long)length > data.Length ) throw new InvalidDataException( "sample data runs past the end" );

		int frames = length / FrameBytes;
		var output = new short[frames * FrameSamples];
		var earlier = new int[8];   // the last eight samples made
		var step = new int[8];

		for ( int f = 0; f < frames; f++ )
		{
			int at = offset + f * FrameBytes;
			int scale = data[at] >> 4, predictor = data[at] & 0xF;
			if ( predictor >= predictors ) throw new InvalidDataException( "sample frame names a predictor its book does not have" );
			int vectors = predictor * order * 8;

			for ( int block = 0; block < 2; block++ )
			{
				for ( int i = 0; i < 8; i++ )
				{
					int b = data[at + 1 + block * 4 + i / 2];
					int nibble = (i & 1) == 0 ? b >> 4 : b & 0xF;
					if ( nibble >= 8 ) nibble -= 16;
					step[i] = nibble << scale;
				}

				int outAt = f * FrameSamples + block * 8;
				for ( int i = 0; i < 8; i++ )
				{
					long total = (long)step[i] << 11;
					for ( int o = 0; o < order; o++ ) total += (long)book[vectors + o * 8 + i] * earlier[8 - order + o];
					for ( int j = 0; j < i; j++ ) total += (long)book[vectors + (order - 1) * 8 + (i - 1 - j)] * step[j];
					output[outAt + i] = (short)Math.Clamp( total >> 11, short.MinValue, short.MaxValue );
				}

				for ( int i = 0; i < 8; i++ ) earlier[i] = output[outAt + i];
			}
		}

		return output;
	}
}

/// <summary>One sample in a bank and how an instrument uses it.</summary>
public sealed class PdSoundInfo
{
	public int Index;
	public int Pan, Volume;
	public int VelocityMin, VelocityMax, KeyMin, KeyMax, KeyBase, Detune;

	/// <summary>Envelope times are in microseconds; volumes run 0 to 127.</summary>
	public int AttackTime, DecayTime, ReleaseTime, AttackVolume, DecayVolume;

	internal int WaveBase, WaveLength, WaveType, Loop, Book;

	/// <summary>
	/// The rate to play the sample at to hear it as recorded. A sample is stored at the pitch of
	/// its base key, and the game plays key 60 at its output rate.
	/// </summary>
	public int NaturalRate( int outputRate ) => (int)MathF.Round( outputRate * MathF.Pow( 2, (KeyBase * 100 + Detune - 6000) / 1200f ) );
}

public sealed class PdInstrument
{
	public int Volume, Pan;
	public List<PdSoundInfo> Sounds = new();
}

public sealed class PdSound
{
	public short[] Samples;

	/// <summary>First and last sample of the part that repeats, or -1 if the sound plays once.</summary>
	public int LoopStart = -1, LoopEnd;
}

/// <summary>
/// A bank of samples in the console's standard layout: a control file of instruments, each a list
/// of sounds (envelope, key range, wave), and a table file holding the sample data the waves point
/// into. All offsets in the control file count from its start.
///
/// The sound effects are one bank with one instrument; music uses another with many.
/// </summary>
public sealed class PdSoundBank
{
	const int Magic = 0x4231;

	readonly byte[] _rom;
	readonly int _ctl, _ctlSize, _tbl, _tblSize;

	public List<PdInstrument> Instruments { get; } = new();

	/// <summary>Every instrument's sounds, in order.</summary>
	public List<PdSoundInfo> Sounds { get; } = new();

	public PdSoundBank( byte[] rom, int ctlOffset, int ctlSize, int tblOffset, int tblSize )
	{
		_rom = rom;
		(_ctl, _ctlSize, _tbl, _tblSize) = (ctlOffset, ctlSize, tblOffset, tblSize);

		try
		{
			if ( ctlSize < 8 || At( 0, 2 ) < 0 || Be.U16( rom, _ctl ) != Magic ) throw new InvalidDataException( "not a sound bank" );

			int banks = Be.U16( rom, _ctl + 2 );
			for ( int b = 0; b < banks; b++ )
			{
				int bank = At( Be.S32( rom, At( 4 + b * 4, 4 ) ), 12 );
				int instruments = Be.U16( rom, bank );
				for ( int i = 0; i < instruments; i++ )
				{
					int offset = Be.S32( rom, At( bank - _ctl + 12 + i * 4, 4 ) );
					if ( offset == 0 ) { Instruments.Add( new PdInstrument() ); continue; }
					Instruments.Add( ReadInstrument( At( offset, 16 ) ) );
				}
			}
		}
		catch ( Exception e ) when ( e is IndexOutOfRangeException or ArgumentException )
		{
			throw new InvalidDataException( "sound bank is cut short" );
		}
	}

	/// <summary>Where an offset in the control file is in the ROM, checked to hold that many bytes.</summary>
	int At( int offset, int bytes )
	{
		if ( offset < 0 || offset + (long)bytes > _ctlSize || _ctl + (long)offset + bytes > _rom.Length ) throw new InvalidDataException( "sound bank points outside itself" );
		return _ctl + offset;
	}

	PdInstrument ReadInstrument( int at )
	{
		var instrument = new PdInstrument { Volume = _rom[at], Pan = _rom[at + 1] };
		int count = Be.S16( _rom, at + 14 );
		for ( int s = 0; s < count; s++ )
		{
			int sound = At( Be.S32( _rom, At( at - _ctl + 16 + s * 4, 4 ) ), 16 );
			int envelope = At( Be.S32( _rom, sound ), 14 );
			int keys = At( Be.S32( _rom, sound + 4 ), 6 );
			int wave = At( Be.S32( _rom, sound + 8 ), 20 );

			var info = new PdSoundInfo
			{
				Index = Sounds.Count,
				Pan = _rom[sound + 12],
				Volume = _rom[sound + 13],
				AttackTime = Be.S32( _rom, envelope ),
				DecayTime = Be.S32( _rom, envelope + 4 ),
				ReleaseTime = Be.S32( _rom, envelope + 8 ),
				AttackVolume = _rom[envelope + 12],
				DecayVolume = _rom[envelope + 13],
				VelocityMin = _rom[keys],
				VelocityMax = _rom[keys + 1],
				KeyMin = _rom[keys + 2],
				KeyMax = _rom[keys + 3],
				KeyBase = _rom[keys + 4],
				Detune = (sbyte)_rom[keys + 5],
				WaveBase = Be.S32( _rom, wave ),
				WaveLength = Be.S32( _rom, wave + 4 ),
				WaveType = _rom[wave + 8],
				Loop = Be.S32( _rom, wave + 12 ),
			};
			info.Book = info.WaveType == 0 ? Be.S32( _rom, wave + 16 ) : 0;

			instrument.Sounds.Add( info );
			Sounds.Add( info );
		}
		return instrument;
	}

	/// <summary>Unpacks one sound's samples.</summary>
	public PdSound Decode( PdSoundInfo info )
	{
		if ( info.WaveBase < 0 || info.WaveLength < 0 || info.WaveBase + (long)info.WaveLength > _tblSize || _tbl + (long)info.WaveBase + info.WaveLength > _rom.Length )
			throw new InvalidDataException( "sound data runs past the end of the sample table" );

		var sound = new PdSound();
		int start = _tbl + info.WaveBase;

		if ( info.WaveType == 0 )
		{
			int book = At( info.Book, 8 );
			int order = Be.S32( _rom, book ), predictors = Be.S32( _rom, book + 4 );
			if ( order < 1 || order > 8 || predictors < 1 || predictors > 16 ) throw new InvalidDataException( "sample book is the wrong size" );
			At( info.Book + 8, order * predictors * 16 );

			var values = new short[order * predictors * 8];
			for ( int i = 0; i < values.Length; i++ ) values[i] = Be.S16( _rom, book + 8 + i * 2 );
			sound.Samples = Vadpcm.Decode( _rom, start, info.WaveLength, values, order, predictors );
		}
		else
		{
			sound.Samples = new short[info.WaveLength / 2];
			for ( int i = 0; i < sound.Samples.Length; i++ ) sound.Samples[i] = Be.S16( _rom, start + i * 2 );
		}

		if ( info.Loop != 0 )
		{
			int loop = At( info.Loop, 12 );
			long first = Be.U32( _rom, loop ), last = Be.U32( _rom, loop + 4 );
			uint count = Be.U32( _rom, loop + 8 );
			if ( count != 0 && first < last && last <= sound.Samples.Length )
			{
				sound.LoopStart = (int)first;
				sound.LoopEnd = (int)last;
			}
		}

		return sound;
	}
}
