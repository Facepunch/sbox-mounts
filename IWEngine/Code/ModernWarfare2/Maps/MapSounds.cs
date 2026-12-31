namespace IWEngine.ModernWarfare2;

/// <summary>The sounds of a map: one that's everywhere, and those of trees, fires and flags, which only run while someone is close.</summary>
[Hide]
public sealed class MapSounds : Component
{
	const float Often = 0.25f;
	const int Most = 24;

	internal string Ambience { get; set; }
	internal (string Name, Vector3 At)[] Places { get; set; } = [];

	readonly List<SoundHandle> _everywhere = [];
	readonly Dictionary<int, SoundHandle> _playing = [];
	TimeUntil _next;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !_next || Sounds is not { } sounds || Scene.Camera is not { IsValid: true } camera ) return;
		_next = Often;
		// Some of these are too short to go on by themselves
		if ( !_everywhere.Any( x => x.IsValid() && x.IsPlaying ) )
		{
			_everywhere.Clear();
			_everywhere.AddRange( sounds.StartAll( Ambience ) );
		}
		var ear = camera.WorldPosition;
		var wanted = Enumerable.Range( 0, Places.Length ).Select( x => (Index: x, Far: Places[x].At.Distance( ear )) ).Where( x => x.Far < sounds.ReachOf( Places[x.Index].Name ) ).OrderBy( x => x.Far ).Take( Most ).Select( x => x.Index ).ToHashSet();
		foreach ( var (index, handle) in _playing.Where( x => !wanted.Contains( x.Key ) || !x.Value.IsValid() || !x.Value.IsPlaying ).ToArray() )
		{
			if ( handle.IsValid() ) handle.Stop( Often );
			_playing.Remove( index );
		}
		foreach ( var index in wanted )
			if ( !_playing.ContainsKey( index ) && sounds.StartAt( Places[index].Name, Places[index].At ) is { } started ) _playing[index] = started;
	}

	protected override void OnDestroy()
	{
		foreach ( var handle in _everywhere.Concat( _playing.Values ) ) if ( handle.IsValid() ) handle.Stop();
	}
}
