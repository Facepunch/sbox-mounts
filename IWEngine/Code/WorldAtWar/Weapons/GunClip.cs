using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>What a first-person animation is for.</summary>
enum GunAction { Idle, EmptyIdle, Fire, LastShot, Rechamber, Reload, ReloadEmpty, ReloadStart, ReloadEnd, Raise, FirstRaise, EmptyRaise, AimedFire, AimedLastShot, AimedRechamber, Pull, Slash, Stab }

/// <param name="Source">The animation as the game has it.</param>
/// <param name="Zone">The zone it's in, which can be another than the gun's.</param>
/// <param name="Length">How long the gun takes over it, which can be shorter than the animation is.</param>
sealed record GunClip( ZoneAnimation Source, string Zone, float Length, bool Loops, (float Time, string Sound)[] Cues )
{
	/// <summary>The game's animation slots.</summary>
	static Dictionary<GunAction, int> Slots => new()
	{
		[GunAction.Idle] = 1,
		[GunAction.EmptyIdle] = 2,
		[GunAction.Fire] = 3,
		[GunAction.LastShot] = 5,
		[GunAction.Rechamber] = 6,
		[GunAction.Reload] = 9,
		[GunAction.ReloadEmpty] = 10,
		[GunAction.ReloadStart] = 11,
		[GunAction.ReloadEnd] = 12,
		[GunAction.Raise] = 13,
		[GunAction.FirstRaise] = 14,
		[GunAction.EmptyRaise] = 20,
		[GunAction.AimedFire] = 30,
		[GunAction.AimedLastShot] = 31,
		[GunAction.AimedRechamber] = 32
	};
	const int AimSlot = 33;

	/// <summary>The part of the animation that it shows, from 0 to 1. Backwards when it ends before it starts, and still when both are the same.</summary>
	public float From { get; init; }
	public float To { get; init; } = 1;

	public string Name => Source.Name;

	/// <summary>How far along the animation is after some time.</summary>
	public float At( float time ) => MathX.Lerp( From, To, Length > 0 ? time / Length : 0 );

	/// <summary>The animation that brings the sights to the eye, which moves nothing but the whole upper body.</summary>
	public static (string Zone, ZoneAnimation Animation) FindAim( ZoneWeapon weapon, Dictionary<string, (string, ZoneAnimation)> animations ) => Find( weapon, AimSlot, animations );

	static (string Zone, ZoneAnimation Animation) Find( ZoneWeapon weapon, int slot, Dictionary<string, (string, ZoneAnimation)> animations ) =>
		slot < weapon.Animations.Length && weapon.Animations[slot] is { Length: > 0 } name ? animations.GetValueOrDefault( name ) : default;

	public static Dictionary<GunAction, GunClip> FindAll( ZoneWeapon weapon, Dictionary<string, (string, ZoneAnimation)> animations )
	{
		var clips = new Dictionary<GunAction, GunClip>();
		foreach ( var (action, slot) in Slots )
		{
			if ( Find( weapon, slot, animations ) is not { Animation: { } animation } found ) continue;
			// The game runs these as fast as it takes to fit the gun's own times
			float length = action switch
			{
				GunAction.Rechamber or GunAction.AimedRechamber => weapon.RechamberTime,
				GunAction.Reload => weapon.ReloadTime,
				GunAction.ReloadEmpty => weapon.ReloadEmptyTime,
				GunAction.ReloadStart => weapon.ReloadStartTime,
				GunAction.ReloadEnd => weapon.ReloadEndTime,
				GunAction.Raise or GunAction.EmptyRaise => weapon.RaiseTime,
				GunAction.FirstRaise => weapon.FirstRaiseTime,
				_ => 0
			};
			if ( length <= 0 ) length = animation.Duration;
			float scale = animation.Duration > 0 ? length / animation.Duration : 1;
			clips[action] = new( animation, found.Zone, length, action is GunAction.Idle or GunAction.EmptyIdle,
				animation.Events.Select( x => (x.Time * scale, SoundOf( weapon, x.Name )) ).Where( x => x.Item2 is not null ).OrderBy( x => x.Item1 ).ToArray() );
		}
		return clips;
	}

	/// <summary>The animation for pulling a pin.</summary>
	public static (string Zone, ZoneAnimation Animation) FindPull( ZoneWeapon weapon, Dictionary<string, (string, ZoneAnimation)> animations ) => Find( weapon, PullSlot, animations );
	const int PullSlot = 4;

	/// <summary>A part of an animation with the sounds in it.</summary>
	/// <param name="length">How long it takes, or 0 for as long as it was made for.</param>
	public static GunClip Part( ZoneWeapon weapon, (string Zone, ZoneAnimation Animation) found, float from, float to, float length = 0 )
	{
		float whole = found.Animation.Duration, start = from * whole, natural = MathF.Abs( to - from ) * whole;
		if ( length <= 0 ) length = natural;
		var cues = to <= from ? [] : found.Animation.Events.Where( x => x.Time >= start && x.Time < to * whole ).Select( x => ((x.Time - start) / natural * length, SoundOf( weapon, x.Name )) ).Where( x => x.Item2 is not null ).OrderBy( x => x.Item1 ).ToArray();
		return new( found.Animation, found.Zone, MathF.Max( length, 0.05f ), from == to, cues ) { From = from, To = to };
	}

	static string SoundOf( ZoneWeapon weapon, string name ) =>
		name.StartsWith( "sndnt#" ) ? name[6..] : weapon.AnimationSounds.GetValueOrDefault( name );
}
