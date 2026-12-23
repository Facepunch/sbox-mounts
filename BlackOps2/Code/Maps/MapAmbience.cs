namespace BlackOps2;

/// <summary>Keeps up everything around a player that a map always has: fires, dust, dripping water and the sounds of all that. What's far away isn't there.</summary>
[Hide]
public sealed class MapAmbience : Component
{
	const float LookStep = 0.35f, EffectReach = 2200, SoundReach = 1600, Slack = 1.2f;
	/// <summary>Fights need most of the room for effects.</summary>
	const int MostEffects = 45, MostParticles = 1300, MostSounds = 14;
	const float RoomFade = 1.5f;

	internal MapScript Script { get; set; }
	/// <summary>Parts of the map that sound like some room. Those with a higher number count more.</summary>
	internal (string Room, int Rank, Volume Place)[] Rooms { get; set; } = [];

	readonly Dictionary<int, LiveEffect> _effects = [];
	readonly Dictionary<int, SoundHandle> _sounds = [];
	readonly List<(string Tone, SoundHandle Handle, float Volume)> _tones = [];
	string _tone;
	TimeUntil _nextLook;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	/// <summary>Play what a script calls by a number.</summary>
	internal void Cue( int number )
	{
		foreach ( var effect in Script?.Effects.Where( x => x.Cue == number ) ?? [] ) EffectSystem.Play( Scene, effect.Effect, effect.At );
	}

	protected override void OnUpdate()
	{
		if ( Script is null || Application.IsDedicatedServer || !Scene.Camera.IsValid() ) return;
		FadeTones();
		if ( !_nextLook ) return;
		_nextLook = LookStep;
		var eye = Scene.Camera.WorldPosition;
		TendEffects( eye );
		TendSounds( eye );
		TendRoom( eye );
	}

	void TendEffects( Vector3 eye )
	{
		foreach ( var (index, effect) in _effects.ToArray() )
			if ( Script.Effects[index].At.Position.Distance( eye ) > EffectReach * Slack )
			{
				effect?.Stop();
				_effects.Remove( index );
			}
		int particles = EffectSystem.Get( Scene )?.Particles ?? 0;
		foreach ( int index in Near( Script.Effects.Length, x => Script.Effects[x].Cue is null ? Script.Effects[x].At.Position : null, eye, EffectReach ).Take( MostEffects ) )
		{
			if ( _effects.Count >= MostEffects || particles > MostParticles ) break;
			// Those that are over don't start again
			if ( _effects.ContainsKey( index ) ) continue;
			_effects[index] = EffectSystem.Play( Scene, Script.Effects[index].Effect, Script.Effects[index].At );
		}
	}

	void TendSounds( Vector3 eye )
	{
		foreach ( var (index, sound) in _sounds.ToArray() )
			if ( !sound.IsValid() || Script.Loops[index].At.Distance( eye ) > SoundReach * Slack )
			{
				if ( sound.IsValid() ) sound.Stop( 0.5f );
				_sounds.Remove( index );
			}
		if ( Sounds is not { } sounds ) return;
		foreach ( int index in Near( Script.Loops.Length, x => Script.Loops[x].At, eye, SoundReach ).Take( MostSounds ) )
			if ( _sounds.Count < MostSounds && !_sounds.ContainsKey( index ) && sounds.Start( Script.Loops[index].Sound, Script.Loops[index].At ) is { } handle ) _sounds[index] = handle;
	}

	static IEnumerable<int> Near( int count, Func<int, Vector3?> place, Vector3 eye, float reach ) =>
		Enumerable.Range( 0, count ).Select( x => (Index: x, Away: place( x )?.Distance( eye ) ?? float.MaxValue) ).Where( x => x.Away < reach ).OrderBy( x => x.Away ).Select( x => x.Index );

	void TendRoom( Vector3 eye )
	{
		var room = Rooms.Where( x => x.Place.Contains( eye ) ).OrderByDescending( x => x.Rank ).Select( x => x.Room ).FirstOrDefault( Script.Rooms.ContainsKey );
		// The first one is for wherever there's no room
		var tone = room is null ? Script.Rooms.Values.FirstOrDefault() : Script.Rooms[room];
		if ( tone == _tone ) return;
		_tone = tone;
		if ( tone is not null && _tones.All( x => x.Tone != tone ) && Sounds?.StartFlat( tone ) is { } handle )
		{
			_tones.Add( (tone, handle, handle.Volume) );
			handle.Volume = 0;
		}
	}

	void FadeTones()
	{
		for ( int i = _tones.Count - 1; i >= 0; i-- )
		{
			var (tone, handle, volume) = _tones[i];
			if ( handle.IsValid() ) handle.Volume = MathX.Approach( handle.Volume, tone == _tone ? volume : 0, volume * Time.Delta / RoomFade );
			if ( handle.IsValid() && (tone == _tone || handle.Volume > 0) ) continue;
			if ( handle.IsValid() ) handle.Stop();
			else if ( tone == _tone ) _tone = null;
			_tones.RemoveAt( i );
		}
	}

	protected override void OnDisabled()
	{
		foreach ( var effect in _effects.Values ) effect?.Stop();
		foreach ( var sound in _sounds.Values.Concat( _tones.Select( x => x.Handle ) ) ) if ( sound.IsValid() ) sound.Stop();
		_effects.Clear();
		_sounds.Clear();
		_tones.Clear();
		_tone = null;
	}
}
