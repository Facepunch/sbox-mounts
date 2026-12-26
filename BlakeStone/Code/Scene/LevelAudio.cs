using Sandbox;
using Sandbox.Mounting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BlakeStone;

// One prepared track per registered level song, shared across session resets.
// The worker only touches the immutable bank and independent chip state.
internal sealed class LevelTrack( int song ) : ResourceLoader<BlakeStoneMount>
{
	readonly CancellationTokenSource stop = new();
	Task<SoundFile> pending;
	internal Task<SoundFile> Prepare()
	{
		if ( IsShutdown || Host?.Audio is not { } audio ) return Task.FromResult<SoundFile>( null );
		return pending ??= Render( audio, stop.Token );
	}
	async Task<SoundFile> Render( AdLib bank, CancellationToken cancellation )
	{
		var render = await GameTask.RunInThreadAsync( () => new AdLib.SongRender( bank, song ) );
		while ( !await GameTask.RunInThreadAsync( render.Advance ) )
			cancellation.ThrowIfCancellationRequested();
		if ( IsShutdown || cancellation.IsCancellationRequested ) return null;
		return SoundFile.FromPcm( Path, render.Pcm, new SoundFile.PcmOptions { Bits = 16, Rate = 44100, Loop = true } );
	}
	protected override object Load() => pending is { IsCompletedSuccessfully: true } ? pending.Result : null;
	protected override void Shutdown()
	{
		stop.Cancel();
		pending = null;
		base.Shutdown();
	}
}

public sealed partial class BlakeWorld
{
	[ConVar( "bstone_music_volume", ConVarFlags.Saved )] public static float MusicVolume { get; set; } = 1;
	[ConVar( "bstone_play_level_music", ConVarFlags.Saved )] public static bool PlayMusic { get; set; } = true;
	SoundHandle music;
	int requested = -1;
	int sequence;
	float volume = -1;
	const string MountId = "bstone";
	[Property] public int MapSlot { get; set; }
	int Track => AdLib.Track( MapSlot );

	void ServiceMusic()
	{
		if ( Application.IsHeadless || !Scene.Camera.IsValid() ) return;
		int next = PlayMusic ? Track : -1;
		if ( requested != next )
		{
			StopMusic();
			if ( PlayMusic )
			{
				requested = next;
				_ = BeginTrack( ++sequence );
			}
		}
		if ( music.IsValid() && volume != MusicVolume ) music.Volume = volume = Math.Clamp( MusicVolume, 0, 1 );
	}
	async Task BeginTrack( int generation )
	{
		try
		{
			if ( MountUtility.FindLoader( $"mount://{MountId}/music/{requested}.vsnd" ) is not LevelTrack track ) return;
			var file = await track.Prepare();
			if ( !this.IsValid() || !Active || generation != sequence || file == null || !Scene.Camera.IsValid() ) return;
			music = Scene.Camera.GameObject.PlaySound( new SoundEvent { Sounds = [file] } );
			if ( !music.IsValid() ) return;
			music.SpacialBlend = 0;
			music.DopplerScale = 0;
			music.DistanceAttenuation = false;
			music.AirAbsorption = false;
			music.OcclusionEnabled = false;
			music.Volume = volume = Math.Clamp( MusicVolume, 0, 1 );
		}
		catch ( OperationCanceledException ) { }
		catch ( Exception err ) { new Sandbox.Diagnostics.Logger( "BlakeStone" ).Warning( $"{MountId} music failed: {err.Message}" ); }
	}
	void StopMusic()
	{
		sequence++;
		requested = -1;
		if ( music.IsValid() ) music.Stop();
		music = null;
	}
	protected override void OnDisabled() => StopMusic();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void PlayCue( int cue, Vector3 position )
	{
		if ( Application.IsHeadless ) return;
		var effect = GameResource.Load<SoundEvent>( $"mount://bstone/sounds/{cue}.sound" );
		if ( effect != null ) Sound.Play( effect, position );
	}
}
