using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

public sealed class SoundLoader( string assetPath ) : ResourceLoader<WarframeMount>
{
	/// <summary>The most that the engine decodes of an Opus sound, in bytes of 16 bit samples.</summary>
	const long LongestOpus = 32 << 20;

	/// <summary>All Opus packets of the game last 20 milliseconds.</summary>
	const int PacketsPerSecond = 50;

	protected override object Load() => Read( Host, assetPath, Path );

	/// <param name="name">What the engine calls it.</param>
	/// <param name="loops">Whether it starts over without a gap. The engine can't do that with Opus.</param>
	internal static SoundFile Read( WarframeMount mount, string assetPath, string name, bool loops = false )
		=> Make( mount, SoundData.Read( mount.ModelHeaders.Read( assetPath ), mount.ModelBodies.Read( assetPath ), mount.ModelDetails.Read( assetPath ) ), name, loops );

	/// <summary>For a recording that is not in the main packages.</summary>
	internal static SoundFile Make( WarframeMount mount, SoundData sound, string name, bool loops = false ) => sound.Codec switch
	{
		SoundCodec.Vorbis => SoundFile.FromOgg( name, mount.VorbisHeaders.ToOgg( sound ), new SoundFile.LoadOptions { Loop = loops } ),
		SoundCodec.Opus => SoundFile.FromOpusPackets( name, sound.Channels, sound.Packets, OpusRate( sound ) ),
		SoundCodec.Pcm => SoundFile.FromPcm( name, sound.Samples, new SoundFile.PcmOptions { Channels = sound.Channels, Rate = (uint)sound.SampleRate, Bits = sound.BitsPerSample, Loop = loops } ),
		_ => throw new NotSupportedException( $"Sound codec {(int)sound.Codec} is not supported" )
	};

	/// <summary>Music of more than three minutes only fits at a lower rate.</summary>
	static int OpusRate( SoundData sound )
		=> new[] { 48000, 24000, 16000, 12000 }.FirstOrDefault( x => (long)sound.Packets.Length * x / PacketsPerSecond * sound.Channels * sizeof( short ) <= LongestOpus, 8000 );
}
