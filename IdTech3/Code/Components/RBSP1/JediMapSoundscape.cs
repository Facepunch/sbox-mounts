namespace IdTech3.jedi;

[Title( "Jedi Academy Ambient Set" ), Category( "Jedi Academy/Maps" )]
public sealed class JediMapSoundscape : Component
{
	[Property, Sync( SyncFlags.FromHost )]
	public string CurrentSet
	{
		get; set;
	}
	[Property]
	public JediMapAudio Ambience
	{
		get; set;
	}
	[Property] public string MountIdent { get; set; } = "jediacademy";
	private string applied;
	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || applied == CurrentSet || !Ambience.IsValid() )
			return;
		applied = CurrentSet;
		var mount = Sandbox.Mounting.Directory.Get( MountIdent );
		string name = CurrentSet ?? "";
		if ( mount is JediMount academy && academy.MapSoundSets.TryGetValue( name, out var set ) )
			ApplySet( Ambience, set, academy.ResolveMountedMapSound );
		else
		{
			Ambience.ChangeAmbientLoop( null );
			Ambience.Waves.Clear();
			Ambience.Repeat = false;
		}
	}

	internal static void ApplySet( JediMapAudio audio, JediSoundSet set, Func<string, string> resolve )
	{
		audio.SourceSet = set.Name;
		audio.Waves = set.Waves.Select( resolve ).Where( path => !string.IsNullOrEmpty( path ) ).ToList();
		audio.Repeat = audio.Waves.Count > 0;
		audio.MinDelay = set.MinDelay;
		audio.MaxDelay = set.MaxDelay;
		audio.MinVolume = set.MinVolume;
		audio.MaxVolume = set.MaxVolume;
		audio.ChangeAmbientLoop( resolve( set.Loop ) );
	}
}