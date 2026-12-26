using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>What a first-person animation is for.</summary>
enum GunAction
{
	Idle, EmptyIdle, Fire, LastShot, Rechamber, Reload, ReloadEmpty, ReloadStart, ReloadEnd, Raise, FirstRaise,
	SprintIn, Sprint, SprintOut, AimedFire, AimedLastShot, AimedRechamber,
	DiveIn, Dive, DiveOut, CrawlIn, CrawlForward, CrawlBack, CrawlRight, CrawlLeft, CrawlOut,
	Slash, Stab, PullPin
}

/// <param name="Source">The animation as the game has it.</param>
/// <param name="Length">How long the gun takes over it, which can be shorter than the animation is.</param>
sealed record GunClip( ZoneAnimation Source, float Length, bool Loops, (float Time, string Sound)[] Cues )
{
	/// <summary>The game's animation slots.</summary>
	static Dictionary<GunAction, int> Slots => new()
	{
		[GunAction.Idle] = 0x01,
		[GunAction.EmptyIdle] = 0x02,
		[GunAction.Fire] = 0x04,
		[GunAction.LastShot] = 0x06,
		[GunAction.Rechamber] = 0x08,
		[GunAction.Reload] = 0x10,
		[GunAction.ReloadEmpty] = 0x12,
		[GunAction.ReloadStart] = 0x13,
		[GunAction.ReloadEnd] = 0x14,
		[GunAction.Raise] = 0x17,
		[GunAction.FirstRaise] = 0x18,
		[GunAction.SprintIn] = 0x20,
		[GunAction.Sprint] = 0x21,
		[GunAction.SprintOut] = 0x22,
		[GunAction.AimedFire] = 0x3D,
		[GunAction.AimedLastShot] = 0x3E,
		[GunAction.AimedRechamber] = 0x40,
		[GunAction.DiveIn] = 0x41,
		[GunAction.Dive] = 0x42,
		[GunAction.DiveOut] = 0x43,
		[GunAction.CrawlIn] = 0x2C,
		[GunAction.CrawlForward] = 0x2D,
		[GunAction.CrawlBack] = 0x2E,
		[GunAction.CrawlRight] = 0x2F,
		[GunAction.CrawlLeft] = 0x30,
		[GunAction.CrawlOut] = 0x31,
		[GunAction.Slash] = 0x09,
		[GunAction.Stab] = 0x0E,
		[GunAction.PullPin] = 0x05
	};
	const int AimSlot = 0x55;

	public string Name => Source.Name;

	/// <summary>The animation that brings the sights to the eye, which moves nothing but the whole upper body.</summary>
	public static ZoneAnimation FindAim( ZoneWeapon weapon, Dictionary<string, ZoneAnimation> animations ) => Find( weapon, AimSlot, animations );

	static ZoneAnimation Find( ZoneWeapon weapon, int slot, Dictionary<string, ZoneAnimation> animations ) =>
		slot < weapon.Animations.Length && weapon.Animations[slot] is { Length: > 0 } name ? animations.GetValueOrDefault( name ) : null;

	public static Dictionary<GunAction, GunClip> FindAll( ZoneWeapon weapon, Dictionary<string, ZoneAnimation> animations )
	{
		var clips = new Dictionary<GunAction, GunClip>();
		bool thrown = Throwables.Has( weapon.Name );
		foreach ( var (action, slot) in Slots )
		{
			if ( action == GunAction.PullPin && !thrown ) continue;
			if ( Find( weapon, slot, animations ) is not { } animation ) continue;
			// The game runs these as fast as it takes to fit the gun's own times
			float length = action switch
			{
				GunAction.Rechamber or GunAction.AimedRechamber => weapon.RechamberTime,
				GunAction.Reload => weapon.ReloadTime,
				GunAction.ReloadEmpty => weapon.ReloadEmptyTime,
				GunAction.ReloadStart => weapon.ReloadStartTime,
				GunAction.ReloadEnd => weapon.ReloadEndTime,
				GunAction.Raise => weapon.RaiseTime,
				GunAction.FirstRaise => weapon.FirstRaiseTime,
				GunAction.PullPin => weapon.HoldTime,
				GunAction.Fire when thrown => weapon.FireTime,
				_ => 0
			};
			if ( length <= 0 ) length = animation.Duration;
			float scale = animation.Duration > 0 ? length / animation.Duration : 1;
			clips[action] = new( animation, length, action is GunAction.Idle or GunAction.EmptyIdle or GunAction.Sprint or GunAction.Dive or (>= GunAction.CrawlForward and <= GunAction.CrawlLeft),
				animation.Events.Select( x => (x.Time * scale, SoundOf( weapon, x.Name )) ).Where( x => x.Item2 is not null ).OrderBy( x => x.Item1 ).ToArray() );
		}
		return clips;
	}

	static string SoundOf( ZoneWeapon weapon, string name ) =>
		name.StartsWith( "sndnt#" ) ? name[6..] : weapon.AnimationSounds.GetValueOrDefault( name );
}
