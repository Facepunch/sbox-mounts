using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;

namespace ShadowsOfTheEmpire;

public sealed partial class GameMount
{
	// Zero-based PC sample slots at 4C568C. Keep unused slots in place so
	// script and replicated NPC IDs always refer to the same recording.
	static readonly string[] Samples =
	[
		"atat_2", "atst_2", "badbike", "bikehit2", "beamlp1", "beeps", "bikelp2",
		"bikeaccel1", null, null, "chime4", "conveyer", "creatatk", "creatdie",
		"creatlrk", "crunch1", "crunch2", "crunch3", "dr-hov-3", "dr-hyd-1", "dr-wlk-1",
		"death2", "disruptr", "door", "droiddn2", "droiddn4", "droidup1", "droidup3",
		"elev2-2", "ex-lrg1", "ex-med1", "ex-smal1", "ex-tiny1", "falcfly", "falcoff",
		null, "flmthrw2", "falclp2", "garddeth", "gardroar", "gardstik", "ig88tlk1",
		"invuln", null, null, "latch1", "lever1", null, "trprscrm4",
		"outgun1", "pistol3", "probalrm", "probe-1", "probfir3", "proton1", "repeater",
		"rumble1", "seeking", "seekpu", "sewer2", null, "spdrgun2", "speeder",
		"splash-3", "stone_loop", "stunpu", "switch01", "target_4", "tie_by1", "ti_ls04",
		"trainlp", "trbolasr", "trprdie1", "trprdie2", "trprdie4", "trprfall4", "v-blast",
		"v-hey", "v-hey2", "v-stop", "v-there", "v-you", "wamproar", "wlkbst03",
	];

	void RegisterAudio( MountContext context )
	{
		foreach ( var sound in Samples )
			if ( sound != null ) RegisterWave( context, sound );

		foreach ( var line in new[] { 14, 15, 16, 17, 18, 21, 24, 26, 27, 29, 37, 38, 39, 40, 41, 42, 43, 44, 46 } )
			RegisterWave( context, $"ilb{line}" );
		foreach ( var line in new[] { 13, 16, 17, 19, 20 } )
			RegisterWave( context, $"ilu{line}" );

		foreach ( var track in new[] { "04", "05", "07", "08", "09", "10", "11", "12", "13", "14" } )
		{
			string file = $"MUSIC/Track{track}.ogg";
			if ( files.FileExists( $"Sdata/{file}" ) )
				context.Add( ResourceType.Sound, $"music/track{track}", new MusicLoader( file ) );
		}
	}

	void RegisterWave( MountContext context, string sound )
	{
		string file = $"{sound}.wav";
		bool required = sound == "switch01";
		if ( !required && !files.FileExists( $"Sdata/{file}" ) ) return;
		try
		{
			using var stream = OpenData( file );
			PcAudio.CheckWave( stream );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or UnauthorizedAccessException )
		{
			if ( required ) throw new InvalidDataException( $"{file}: {e.Message}", e );
			context.AddError( $"{file}: {e.Message}" );
			return;
		}

		bool loop = sound is "atat_2" or "badbike" or "bikelp2" or "falcfly" or "falclp2" or "probe-1"
			or "seeking" or "sewer2" or "speeder" or "tie_by1" or "trainlp";
		context.Add( ResourceType.Sound, $"sounds/{sound}", new WaveLoader( file, loop ) );

		// One recording can have different playback modes in different scenes.
		switch ( sound )
		{
			case "atat_2": context.Add( ResourceType.Sound, "sounds/atat_2_once", new WaveLoader( file, false ) ); break;
			case "repeater": context.Add( ResourceType.Sound, "sounds/repeater_loop", new WaveLoader( file, true ) ); break;
			case "rumble1": context.Add( ResourceType.Sound, "sounds/destroyer_rumble", new WaveLoader( file, true ) ); break;
		}
	}

	sealed class WaveLoader( string file, bool loop ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( IsShutdown ) return null;
			using var stream = Host.OpenData( file );
			return SoundFile.FromWav( Path, PcAudio.ReadWave( stream ), new SoundFile.LoadOptions { Loop = loop } );
		}
	}

	sealed class MusicLoader( string file ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( IsShutdown ) return null;
			using var stream = Host.OpenData( file );
			return SoundFile.FromOgg( Path, PcAudio.ReadMusic( stream ), new SoundFile.LoadOptions { Loop = true } );
		}
	}
}
