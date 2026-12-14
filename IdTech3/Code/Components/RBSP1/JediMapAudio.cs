namespace IdTech3.jedi;

/// <summary>Client-local map audio with serializable paths and lazy, mounted sound resources.</summary>
[Title( "Jedi Academy Map Sound" ), Category( "Jedi Academy/Maps" )]
public sealed class JediMapAudio : Component
{
	[Property]
	public string SourceSet
	{
		get; set;
	}
	[Property]
	public string LoopPath
	{
		get; set;
	}
	[Property]
	public string IntroPath
	{
		get; set;
	}
	[Property] public List<string> Waves { get; set; } = new();
	[Property]
	public bool Global
	{
		get; set;
	}
	[Property]
	public bool IsMusic
	{
		get; set;
	}
	private bool UsesMusicMixer => IsMusic || SourceSet == "worldspawn.music";
	[Property]
	public bool AtActivator
	{
		get; set;
	}
	[Property]
	public bool ToggleLoop
	{
		get; set;
	}
	[Property]
	public bool Repeat
	{
		get; set;
	}
	[Property] public float MinDelay { get; set; } = 10;
	[Property] public float MaxDelay { get; set; } = 25;
	[Property] public float MinVolume { get; set; } = 1;
	[Property] public float MaxVolume { get; set; } = 1;
	[Property] public float Radius { get; set; } = 1250;
	[Property]
	public bool AmbientFalloff
	{
		get; set;
	}
	[Property] public float Volume { get; set; } = 1;
	[Property, Sync( SyncFlags.FromHost )] public bool PlaybackEnabled { get; set; } = true;
	private SoundHandle loop;
	private SoundHandle fadingLoop;
	private float fadeStarted = -10;
	private const float AmbientFadeTime = .65f;

	internal void ChangeAmbientLoop( string path )
	{
		if ( LoopPath != path )
		{
			fadingLoop?.Stop();
			fadingLoop = loop;
			loop = null;
			LoopPath = path;
			loopAttempted = false;
			fadeStarted = Time.Now;
		}
		Schedule();
	}
	private SoundHandle intro;
	private bool loopAttempted;
	private readonly List<SoundHandle> shots = new();
	private float nextWave;
	private bool initialized;
	private bool lastActive;
	public int ActiveHandles => (loop?.IsPlaying == true ? 1 : 0) + (intro?.IsPlaying == true ? 1 : 0) + shots.Count( s => s.IsPlaying );
	protected override void OnStart() => TickAudio();
	protected override void OnUpdate() => TickAudio();
	/// <summary>Does not run in editor scenes or on dedicated servers.</summary>
	public void TickAudio()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer )
			return;
		if ( !initialized )
		{
			initialized = true;
			lastActive = PlaybackEnabled;
			Schedule();
			if ( PlaybackEnabled && !string.IsNullOrEmpty( IntroPath ) )
				intro = Play( IntroPath, false, WorldPosition, Volume );
		}
		if ( lastActive != PlaybackEnabled )
		{
			lastActive = PlaybackEnabled;
			loopAttempted = false;
			Schedule();
			if ( !PlaybackEnabled )
				StopAudio();
		}
		shots.RemoveAll( s => s.IsStopped );
		float fade = Math.Clamp( (Time.Now - fadeStarted) / AmbientFadeTime, 0, 1 );
		if ( fadingLoop != null )
		{
			fadingLoop.Volume = Volume * (1 - fade);
			if ( fade >= 1 )
			{
				fadingLoop.Stop();
				fadingLoop = null;
			}
		}
		if ( !PlaybackEnabled )
			return;
		if ( UsesMusicMixer )
		{
			ConfigureMusic( intro );
			ConfigureMusic( loop );
		}
		// A newly queued voice may not report IsPlaying until the audio thread starts it.
		if ( intro != null && !intro.IsStopped )
			return;
		intro = null;
		if ( !string.IsNullOrEmpty( LoopPath ) )
		{
			if ( loop == null && !loopAttempted )
			{
				loopAttempted = true;
				loop = Play( LoopPath, true, WorldPosition, Volume * fade );
			}
			if ( loop != null )
			{
				if ( !UsesMusicMixer )
					loop.Position = WorldPosition;
				loop.Volume = Volume * fade;
			}
		}
		if ( Repeat && Waves.Count > 0 && Time.Now >= nextWave )
		{
			PlayWave( WorldPosition );
			Schedule();
		}
	}
	private void Schedule() => nextWave = Time.Now + MathF.Max( .1f, MinDelay + (MaxDelay - MinDelay) * Game.Random.Float( 0, 1 ) );
	public void Use( GameObject activator )
	{
		if ( !Networking.IsHost )
			return;
		if ( ToggleLoop )
			PlaybackEnabled = !PlaybackEnabled;
		else
			PlayTriggered( AtActivator && activator.IsValid() ? activator.WorldPosition : WorldPosition );
	}
	[Rpc.Broadcast]
	private void PlayTriggered( Vector3 position )
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer )
			return;
		PlayWave( position );
	}
	private void PlayWave( Vector3 position )
	{
		if ( Waves.Count == 0 )
			return;
		var sound = Play( Waves[Game.Random.Int( 0, Waves.Count - 1 )], false, position, Volume * (MinVolume + (MaxVolume - MinVolume) * Game.Random.Float( 0, 1 )) );
		if ( sound != null )
			shots.Add( sound );
	}
	private SoundHandle Play( string path, bool looping, Vector3 position, float volume )
	{
		var handle = PlaySample( GameObject, path, looping, position, Global || UsesMusicMixer, volume, Radius, AmbientFalloff );
		if ( UsesMusicMixer )
			ConfigureMusic( handle );
		return handle;
	}
	private static void ConfigureMusic( SoundHandle handle )
	{
		if ( handle == null )
			return;
		handle.TargetMixer = Sandbox.Audio.Mixer.FindMixerByName( "Music" );
		handle.SpacialBlend = 0;
		handle.ListenLocal = true;
		handle.DopplerScale = 0;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		handle.ReverbEnabled = false;
		handle.FollowParent = false;
		handle.Parent = null;
		handle.Position = Vector3.Zero;
	}
	internal static void SpawnMusic( GameObject root, string value, Func<string, string> resolve )
	{
		var tracks = (value ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( tracks.Length == 0 || resolve( tracks[0] ) is not { } first )
			return;

		var audio = new GameObject( root, true, "Map music" ).AddComponent<JediMapAudio>();
		audio.Global = true;
		audio.IsMusic = true;
		audio.LoopPath = tracks.Length > 1 ? resolve( tracks[1] ) ?? first : first;
		if ( tracks.Length > 1 )
			audio.IntroPath = first;
		audio.Volume = .5f;
		audio.SourceSet = "worldspawn.music";
	}

	public static SoundHandle PlaySample( GameObject parent, string path, bool looping, Vector3 position, bool global, float volume, float radius, bool ambientFalloff )
	{
		if ( string.IsNullOrEmpty( path ) || Application.IsDedicatedServer )
			return null;
		string resource = path.StartsWith( "mount://", StringComparison.Ordinal )
			? (looping ? path + "/loop.vsnd" : path)
			: "mount://jediacademy/" + path + ".vsnd" + (looping ? "/loop.vsnd" : "");
		var file = SoundFile.Load( resource );
		if ( file == null || file.IsError || !file.IsValidForPlayback )
			return null;
		var handle = Sound.PlayFile( file );
		if ( handle == null )
			return null;
		handle.Parent = parent;
		handle.FollowParent = true;
		handle.Position = position;
		handle.Volume = volume;
		handle.ListenLocal = false;
		handle.SpacialBlend = global ? 0 : 1;
		handle.DistanceAttenuation = !global;
		handle.Distance = MathF.Max( radius, 1 );
		handle.OcclusionEnabled = false;
		handle.ReverbEnabled = false;
		if ( ambientFalloff )
			handle.Falloff = new Curve( new Curve.Frame( 0, 1 ), new Curve.Frame( .5f, 1 ), new Curve.Frame( 1, 0 ) );
		return handle;
	}
	protected override void OnDisabled()
	{
		StopAudio();
		initialized = false;
	}
	protected override void OnDestroy() => StopAudio();
	public void ResetAudio()
	{
		StopAudio();
		initialized = false;
		loopAttempted = false;
	}
	private void StopAudio()
	{
		fadingLoop?.Stop();
		fadingLoop = null;
		intro?.Stop();
		intro = null;
		loop?.Stop();
		loop = null;
		foreach ( var shot in shots )
			shot.Stop();
		shots.Clear();
		loopAttempted = false;
	}
}
