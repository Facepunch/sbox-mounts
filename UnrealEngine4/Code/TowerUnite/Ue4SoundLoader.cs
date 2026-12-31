using System;
using System.Buffers.Binary;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class Ue4SoundLoader( string package ) : ResourceLoader<TowerUniteMount>
{
	readonly string _package = package;

	protected override object Load()
	{
		var parsed = Host.ReadPackage( _package ) ?? throw new InvalidDataException( $"Missing sound package {_package}" );
		var wave = UeSound.ParseWave( parsed );
		var options = new SoundFile.LoadOptions { Loop = wave.Loop };
		if ( wave.Format == UeSoundFormat.Ogg )
			return SoundFile.FromOgg( Path, wave.Data, options );
		return SoundFile.FromWav( Path, BuildWav( wave ), options );
	}

	static byte[] BuildWav( UeSoundWave wave )
	{
		var data = wave.Data;
		var wav = new byte[44 + data.Length];
		var span = wav.AsSpan();
		"RIFF"u8.CopyTo( span );
		BinaryPrimitives.WriteInt32LittleEndian( span[4..], 36 + data.Length );
		"WAVE"u8.CopyTo( span[8..] );
		"fmt "u8.CopyTo( span[12..] );
		BinaryPrimitives.WriteInt32LittleEndian( span[16..], 16 );
		BinaryPrimitives.WriteInt16LittleEndian( span[20..], 1 );
		BinaryPrimitives.WriteInt16LittleEndian( span[22..], (short)wave.Channels );
		BinaryPrimitives.WriteInt32LittleEndian( span[24..], wave.SampleRate );
		BinaryPrimitives.WriteInt32LittleEndian( span[28..], wave.SampleRate * wave.Channels * 2 );
		BinaryPrimitives.WriteInt16LittleEndian( span[32..], (short)( wave.Channels * 2 ) );
		BinaryPrimitives.WriteInt16LittleEndian( span[34..], 16 );
		"data"u8.CopyTo( span[36..] );
		BinaryPrimitives.WriteInt32LittleEndian( span[40..], data.Length );
		data.CopyTo( span[44..] );
		return wav;
	}
}
