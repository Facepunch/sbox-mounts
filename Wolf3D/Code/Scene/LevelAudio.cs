using Sandbox;
using Sandbox.Mounting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Wolf3D;

// One prepared track per registered level song, shared across session resets.
// The worker only touches the immutable bank and independent chip state.
internal sealed class LevelTrack( int song ) : ResourceLoader<WolfMount>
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

public sealed partial class WolfWorld
{
	[ConVar( "wolf3d_music_volume", ConVarFlags.Saved )] public static float MusicVolume { get; set; } = 1;
	[ConVar( "wolf3d_play_level_music", ConVarFlags.Saved )] public static bool PlayMusic { get; set; } = true;
	SoundHandle music;
	int requested = -1;
	int sequence;
	float volume = -1;
	[Property] public int MapSlot { get; set; }
	[Property] public bool Spear { get; set; }
	internal string MountId => Spear ? "spear" : "wolf3d";
	public int FloorNumber => Spear ? MapSlot + 1 : MapSlot % 10 + 1;
	int Track => Completed ? (Victory && !Spear ? 24 : 16) : ClassicMap.Song( MapSlot, Spear );

	void ServiceMusic()
	{
		if ( Portable || Application.IsHeadless || !Scene.Camera.IsValid() ) return;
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
		catch ( Exception err ) { new Sandbox.Diagnostics.Logger( "Wolf3D" ).Warning( $"{MountId} music failed: {err.Message}" ); }
	}
	void StopMusic()
	{
		sequence++;
		requested = -1;
		if ( music.IsValid() ) music.Stop();
		music = null;
	}
	protected override void OnDisabled() => StopMusic();

	internal void PlayEffect( int ordinal, Vector3 position ) => PlayCue( 64 + ordinal, position );
}
