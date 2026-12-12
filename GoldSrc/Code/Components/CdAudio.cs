namespace GoldSrc.Maps;

public sealed class CdAudio : MapEntity, Component.ITriggerListener
{
	[Property] public int Track { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public string SoundPath { get; set; }
	private static readonly string[] Tracks = [null, null, "Half-Life01", "Prospero01", "Half-Life12", "Half-Life07",
		"Half-Life10", "Suspense01", "Suspense03", "Half-Life09", "Half-Life02", "Half-Life13", "Half-Life04",
		"Half-Life15", "Half-Life14", "Half-Life16", "Suspense02", "Half-Life03", "Half-Life08", "Prospero02",
		"Half-Life05", "Prospero04", "Half-Life11", "Half-Life06", "Prospero03", "Half-Life17", "Prospero05",
		"Suspense05", "Suspense07"];

	internal static string FileName( int track ) => track >= 0 && track < Tracks.Length ? Tracks[track] : null;

	protected override async void OnStart()
	{
		if ( !Networking.IsHost || Radius <= 0 ) return;
		await Task.DelaySeconds( 1 );
		while ( CanTrigger )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( player.WorldPosition.DistanceSquared( WorldPosition ) > Radius * Radius ) continue;
				Trigger( player.GameObject );
				return;
			}
			await Task.DelaySeconds( 0.5f );
		}
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( other.GetComponentInParent<PlayerController>().IsValid() ) Trigger();
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost ) return;
		if ( Track == -1 || SoundPath is not null ) Play( SoundPath );
		Kill();
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void Play( string path )
	{
		var player = Game.ActiveScene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( player.IsValid() ) player.GameObject.GetOrAddComponent<CdPlayer>().Play( path );
	}
}

[Hide]
public sealed class CdPlayer : Component
{
	private SoundHandle _track;
	internal void Play( string path )
	{
		_track?.Stop();
		if ( path is null || SoundFile.Load( path ) is not {} file ) return;
		_track = Sound.PlayFile( file );
		if ( !_track.IsValid() ) return;
		_track.ListenLocal = true;
		_track.ReverbEnabled = false;
		_track.DopplerScale = 0;
		_track.TargetMixer = Sandbox.Audio.Mixer.FindMixerByName( "Music" ) ?? Sandbox.Audio.Mixer.Master;
	}

	protected override void OnDisabled() => _track?.Stop();
}
