using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>What a first-person animation is for.</summary>
enum GunAction { Idle, Pull, EmptyIdle, Fire, LastShot, Rechamber, Slash, Stab, Reload, ReloadEmpty, ReloadStart, ReloadEnd, Raise, FirstRaise, AltRaise, EmptyRaise, SprintIn, SprintLoop, SprintOut, AimedFire, AimedLastShot, AimedRechamber, Detonate, PutAway, TakeBack }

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
		[GunAction.Pull] = 4,
		[GunAction.LastShot] = 5,
		[GunAction.Rechamber] = 6,
		[GunAction.Slash] = 7,
		[GunAction.Stab] = 8,
		[GunAction.Reload] = 9,
		[GunAction.ReloadEmpty] = 10,
		[GunAction.ReloadStart] = 11,
		[GunAction.ReloadEnd] = 12,
		[GunAction.Raise] = 13,
		[GunAction.FirstRaise] = 14,
		[GunAction.AltRaise] = 17,
		[GunAction.EmptyRaise] = 21,
		[GunAction.SprintIn] = 23,
		[GunAction.SprintLoop] = 24,
		[GunAction.SprintOut] = 25,
		[GunAction.AimedFire] = 32,
		[GunAction.AimedLastShot] = 33,
		[GunAction.AimedRechamber] = 34,
		[GunAction.Detonate] = 29,
		// Quickly, to have the hands free for a moment
		[GunAction.PutAway] = 20,
		[GunAction.TakeBack] = 19
	};
	const int AimSlot = 35;

	/// <summary>Whether it's one that the arms drift back to.</summary>
	public static bool IsRest( string name ) => name.EndsWith( "idle", StringComparison.OrdinalIgnoreCase ) || name.EndsWith( "sprint_loop", StringComparison.OrdinalIgnoreCase );

	public string Name => Source.Name;

	/// <summary>The animation that brings the sights to the eye, which moves nothing but all of it together.</summary>
	public static (string Zone, ZoneAnimation Animation) FindAim( ZoneWeapon weapon, GunParts parts ) => Find( weapon, AimSlot, parts );

	static (string Zone, ZoneAnimation Animation) Find( ZoneWeapon weapon, int slot, GunParts parts, bool left = false ) =>
		(left ? weapon.LeftAnimations : weapon.Animations).ElementAtOrDefault( slot ) is { Length: > 0 } name ? parts.Animations.GetValueOrDefault( name ) : default;

	public static Dictionary<GunAction, GunClip> FindAll( ZoneWeapon weapon, GunParts parts, bool left = false )
	{
		var clips = new Dictionary<GunAction, GunClip>();
		foreach ( var (action, slot) in Slots )
		{
			if ( Find( weapon, slot, parts, left ) is not { Animation: { } animation } found ) continue;
			// The game runs these as fast as it takes to fit the gun's own times
			float length = action switch
			{
				GunAction.Rechamber or GunAction.AimedRechamber => weapon.RechamberTime,
				GunAction.Slash => weapon.MeleeTime,
				GunAction.Stab => weapon.ChargeTime,
				GunAction.Reload => weapon.ReloadTime,
				GunAction.ReloadEmpty => weapon.ReloadEmptyTime,
				GunAction.ReloadStart => weapon.ReloadStartTime,
				GunAction.ReloadEnd => weapon.ReloadEndTime,
				GunAction.Raise or GunAction.EmptyRaise => weapon.RaiseTime,
				GunAction.FirstRaise => weapon.FirstRaiseTime,
				GunAction.AltRaise => weapon.AltRaiseTime,
				GunAction.PutAway => weapon.QuickDropTime,
				GunAction.TakeBack => weapon.QuickRaiseTime,
				GunAction.SprintIn => weapon.SprintInTime,
				GunAction.SprintLoop => weapon.SprintLoopTime,
				GunAction.SprintOut => weapon.SprintOutTime,
				_ => 0
			};
			if ( length <= 0 ) length = animation.Duration;
			float scale = animation.Duration > 0 ? length / animation.Duration : 1;
			clips[action] = new( animation, found.Zone, length, action is GunAction.Idle or GunAction.EmptyIdle or GunAction.SprintLoop,
				animation.Events.Select( x => (x.Time * scale, SoundOf( weapon, x.Name )) ).Where( x => x.Item2 is not null ).OrderBy( x => x.Item1 ).ToArray() );
		}
		if ( IsSpent( weapon ) && (clips.GetValueOrDefault( GunAction.FirstRaise ) ?? clips.GetValueOrDefault( GunAction.Raise )) is { } raise ) clips[GunAction.Reload] = raise;
		return clips;
	}

	/// <summary>Whether the campaign throws it away after one shot. Here people take out another.</summary>
	public static bool IsSpent( ZoneWeapon weapon ) => !weapon.Segmented && weapon.ReloadTime < 0.5f && weapon.ClipSize == 1;

	public static string SoundOf( ZoneWeapon weapon, string name ) =>
		name.StartsWith( "sndnt#" ) ? name[6..] : weapon.AnimationSounds.GetValueOrDefault( name );
}
