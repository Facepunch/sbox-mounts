namespace Unity;

/// <summary>Clips heard everywhere, one at random after each wait, as a game's ambience player does. Ones marked once play once.</summary>
[Title( "Unity Ambience" ), Category( "Unity" ), Icon( "graphic_eq" )]
public sealed class UnityAmbience : Component
{
	[Property] public List<SoundFile> Sounds { get; set; } = [];
	/// <summary>Which of <see cref="Sounds"/> play only once.</summary>
	[Property] public List<int> Once { get; set; } = [];
	[Property, Range( 0, 1 )] public float Volume { get; set; } = 1;
	/// <summary>Seconds before the first clip.</summary>
	[Property] public float FirstDelay { get; set; }
	/// <summary>Seconds between clips, picked between these each time.</summary>
	[Property] public float MinDelay { get; set; }
	[Property] public float MaxDelay { get; set; }

	readonly HashSet<int> played = [];
	TimeUntil next;
	SoundHandle playing;

	protected override void OnStart() => next = FirstDelay;

	protected override void OnUpdate()
	{
		if ( !next ) return;
		// With no wait between clips, each starts when the last ends.
		if ( MaxDelay <= 0 && playing is { IsPlaying: true } ) return;
		next = Game.Random.Float( MinDelay, MaxDelay );
		var left = Enumerable.Range( 0, Sounds.Count ).Where( i => Sounds[i] is not null && !played.Contains( i ) ).ToList();
		if ( left.Count == 0 ) return;
		int pick = Game.Random.FromList( left );
		if ( Once.Contains( pick ) ) played.Add( pick );
		playing = Sound.Play( new SoundEvent { Sounds = [Sounds[pick]], Volume = Volume, UI = true }, WorldPosition );
	}
}
