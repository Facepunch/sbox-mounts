using System;

namespace Source1.R2;

internal static class WeaponModProfile
{
	public const int MaxOptics = 1;
	public const int MaxPerks = 2;

	public static readonly string[] Supported = ["extended_ammo", "pas_fast_reload", "pas_fast_ads", "pas_run_and_gun", "hcog", "redline_sight", "holosight", "threat_scope", "aog"];

	public static bool IsOptic( string id ) => id is "hcog" or "redline_sight" or "holosight" or "threat_scope" or "aog";
	public static bool IsSupported( string id ) => id is not null && Supported.Contains( id, StringComparer.Ordinal );

	public static bool OwnsEffectiveField( string id, string key ) => id switch
	{
		"extended_ammo" => key is "ammo_clip_size" or "ammo_default_total" or "ammo_stockpile_max",
		"pas_fast_reload" => key is "reload_time" or "reloadempty_time",
		"pas_fast_ads" => key is "zoom_time_in" or "zoom_time_out",
		"pas_run_and_gun" => key is "primary_fire_does_not_block_sprint" or "crosshair_force_sprint_fade_disabled",
		_ when IsOptic( id ) => key.StartsWith( "ui", StringComparison.Ordinal ) || key == "viewmodel_offset_ads" || key == "zoom_fov" || key.StartsWith( "bodygroup", StringComparison.Ordinal )
			|| key.StartsWith( "sway_", StringComparison.Ordinal ) || key.StartsWith( "bob_", StringComparison.Ordinal ),
		_ => false
	};

	public static bool IsValidSelection( IReadOnlyList<string> selected )
	{
		if ( selected is null || selected.Count > MaxOptics + MaxPerks ) return false;
		var seen = new HashSet<string>( StringComparer.Ordinal );
		var optics = 0;
		var perks = 0;
		foreach ( var id in selected )
		{
			if ( !IsSupported( id ) || !seen.Add( id ) ) return false;
			if ( IsOptic( id ) ) optics++;
			else perks++;
		}
		return optics <= MaxOptics && perks <= MaxPerks;
	}

	public static string[] RollRandom( IReadOnlyList<string> candidates, System.Random rng )
	{
		ArgumentNullException.ThrowIfNull( candidates );
		ArgumentNullException.ThrowIfNull( rng );
		var available = Supported.Where( id => candidates.Contains( id, StringComparer.Ordinal ) ).ToArray();
		var optics = available.Where( IsOptic ).ToArray();
		var perks = available.Where( id => !IsOptic( id ) ).ToArray();
		var chosen = new HashSet<string>( StringComparer.Ordinal );
		if ( optics.Length > 0 )
		{
			// Include the weapon's stock iron sights as an equal option alongside mounted optics.
			var optic = rng.Next( optics.Length + 1 );
			if ( optic < optics.Length ) chosen.Add( optics[optic] );
		}
		var perkCount = Math.Min( MaxPerks, perks.Length );
		for ( var i = 0; i < perkCount; i++ )
		{
			var pick = rng.Next( i, perks.Length );
			(perks[i], perks[pick]) = (perks[pick], perks[i]);
			chosen.Add( perks[i] );
		}
		if ( chosen.Count == 0 && optics.Length > 0 )
			chosen.Add( optics[rng.Next( optics.Length )] );
		return Supported.Where( chosen.Contains ).ToArray();
	}
}

internal record struct WeaponChargeProfile
{
	public bool Enabled { get; set; }
	public float ChargeSeconds { get; set; }
	public float DrainSeconds { get; set; }
	public float DrainDelay { get; set; }
	public int InitialReserve { get; set; }
	public int MaximumReserve { get; set; }
	public bool InfiniteReserve { get; set; }

	public readonly bool Valid => Enabled && float.IsFinite( ChargeSeconds ) && ChargeSeconds is > 0 and <= 30
		&& float.IsFinite( DrainSeconds ) && DrainSeconds is >= 0 and <= 30
		&& float.IsFinite( DrainDelay ) && DrainDelay is >= 0 and <= 30 && MaximumReserve is > 0 and <= 10000;
}

internal record struct WeaponChargeState
{
	public bool Charging { get; set; }
	public bool FiredOnPress { get; set; }
	public double ChangedAt { get; set; }
	public float InitialFraction { get; set; }
	public double ReadyAt { get; set; }

	public readonly float Fraction( WeaponChargeProfile profile, double now )
	{
		if ( !profile.Valid || !double.IsFinite( now ) ) return 0;
		var elapsed = Math.Max( 0, now - ChangedAt );
		if ( Charging ) return (float)Math.Clamp( InitialFraction + elapsed / profile.ChargeSeconds, 0, 1 );
		if ( profile.DrainSeconds <= 0 ) return 0;
		return (float)Math.Clamp( InitialFraction - Math.Max( 0, elapsed - profile.DrainDelay ) / profile.DrainSeconds, 0, 1 );
	}


	public bool Begin( WeaponChargeProfile profile, double now )
	{
		if ( !profile.Valid || !double.IsFinite( now ) || Charging || FiredOnPress || now < ReadyAt ) return false;
		InitialFraction = Fraction( profile, now );
		ChangedAt = now;
		Charging = true;
		return true;
	}

	public void Release( WeaponChargeProfile profile, double now )
	{
		if ( !double.IsFinite( now ) ) return;
		if ( Charging )
		{
			InitialFraction = Fraction( profile, now );
			ChangedAt = now;
			Charging = false;
		}
		FiredOnPress = false;
	}

	public void AcceptedShot( double now, float interval )
	{
		Charging = false;
		FiredOnPress = true;
		InitialFraction = 0;
		ChangedAt = now;
		ReadyAt = now + (float.IsFinite( interval ) ? Math.Clamp( interval, 0.015f, 30 ) : 1f);
	}

	public void Cancel( double now )
	{
		Charging = false;
		FiredOnPress = false;
		InitialFraction = 0;
		ChangedAt = now;
	}
}


internal record struct WeaponHeatProfile
{
	public bool Enabled { get; set; }
	public float RefillRate { get; set; }
	public float RefillDelay { get; set; }
	public float CooldownSeconds { get; set; }
	public float FireDuration { get; set; }

	public readonly bool Valid => Enabled && float.IsFinite( RefillRate ) && RefillRate is > 0 and <= 1000
		&& float.IsFinite( RefillDelay ) && RefillDelay is >= 0 and <= 30
		&& float.IsFinite( CooldownSeconds ) && CooldownSeconds is >= 0 and <= 30
		&& float.IsFinite( FireDuration ) && FireDuration is >= 0 and <= 30;
}

internal record struct WeaponHeatState
{
	public bool FiringRun { get; set; }
	public bool HasFired { get; set; }
	public double LastShot { get; set; }
	public double VentUntil { get; set; }
	public bool Recovering { get; set; }
	public double RefillTimestamp { get; set; }

	public readonly bool CanFire( int clip, int minimum, int cost, double now ) => now >= VentUntil
		&& clip >= (FiringRun ? cost : Math.Max( minimum, cost ));

	public void AcceptedShot( double now )
	{
		HasFired = true;
		FiringRun = true;
		LastShot = now;
		Recovering = false;
	}

	public bool Stop( WeaponHeatProfile profile, int clip, double now )
	{
		if ( !FiringRun ) return false;
		FiringRun = false;
		if ( clip <= 0 ) return false;
		VentUntil = Math.Max( VentUntil, now + profile.CooldownSeconds );
		return true;
	}

	public int Recover( WeaponHeatProfile profile, int clip, int maximum, bool reloading, double now, float delta )
	{
		if ( !profile.Valid || !HasFired || clip <= 0 || clip >= maximum || reloading || FiringRun
			|| now <= LastShot + profile.FireDuration + profile.RefillDelay + profile.CooldownSeconds )
		{
			Recovering = false;
			return clip;
		}
		if ( !Recovering )
		{
			RefillTimestamp = now - Math.Max( 0, float.IsFinite( delta ) ? delta : 0 );
			Recovering = true;
		}
		var accrued = Math.Max( 0, now - RefillTimestamp ) * profile.RefillRate;
		var rounds = (int)Math.Min( maximum - clip, Math.Floor( accrued ) );
		if ( rounds <= 0 ) return clip;
		RefillTimestamp += rounds / (double)profile.RefillRate;
		return clip + rounds;
	}
}

internal record struct WeaponSpinUpProfile
{
	public float BaseRate { get; set; }
	public float MaximumRate { get; set; }
	public float SpeedupSeconds { get; set; }
	public float CooldownSeconds { get; set; }
	public bool UseAds { get; set; }

	public readonly bool Enabled => float.IsFinite( BaseRate ) && BaseRate is >= 0.1f and <= 60
		&& float.IsFinite( MaximumRate ) && MaximumRate is >= 0.1f and <= 60
		&& (UseAds || float.IsFinite( SpeedupSeconds ) && SpeedupSeconds > 0);

	public readonly float Interval( float fraction, float fallback ) => Enabled
		? 1f / float.Lerp( BaseRate, MaximumRate, float.IsFinite( fraction ) ? Math.Clamp( fraction, 0, 1 ) : 0 ) : fallback;
}

internal struct WeaponSpinUpState
{
	public bool Firing { get; private set; }
	double _changedAt;
	float _fraction;

	public readonly float Fraction( WeaponSpinUpProfile profile, double now )
	{
		if ( !profile.Enabled || !double.IsFinite( now ) ) return 0;
		var elapsed = Math.Max( 0, now - _changedAt );
		if ( Firing ) return profile.SpeedupSeconds > 0 ? (float)Math.Clamp( _fraction + elapsed / profile.SpeedupSeconds, 0, 1 ) : 0;
		return profile.CooldownSeconds > 0 && float.IsFinite( profile.CooldownSeconds )
			? (float)Math.Clamp( _fraction - elapsed / profile.CooldownSeconds, 0, 1 ) : 0;
	}

	public void Start( WeaponSpinUpProfile profile, double now )
	{
		if ( Firing || !double.IsFinite( now ) ) return;
		_fraction = Fraction( profile, now );
		_changedAt = now;
		Firing = true;
	}

	public void Stop( WeaponSpinUpProfile profile, double now )
	{
		if ( !Firing || !double.IsFinite( now ) ) return;
		_fraction = Fraction( profile, now );
		_changedAt = now;
		Firing = false;
	}
}

internal record struct WeaponRechamberProfile
{
	public const float MaxPlaybackRate = 12f;

	public float AnimationSeconds { get; set; }
	public float BoltSeconds { get; set; }
	public float ReadySeconds { get; set; }
}

internal record struct WeaponRechamberState
{
	public bool Pending { get; set; }
	public bool Active { get; set; }
	public bool NeedsBolt { get; set; }
	public int Serial { get; set; }
	public double FireEndsAt { get; set; }
	public double StartedAt { get; set; }
	public float Duration { get; set; }
	public float ScriptDuration { get; set; }
	public float ReadySeconds { get; set; }
	public float AnimationDuration { get; set; }
	public float BoltSeconds { get; set; }

	public readonly WeaponRechamberState Shot( double now, float fireInterval, float seconds, bool semiAuto, WeaponRechamberProfile profile = default )
	{
		if ( !semiAuto || !float.IsFinite( seconds ) || seconds <= 0 ) return this;
		var animation = profile.AnimationSeconds > 0 ? MathF.Max( seconds, profile.AnimationSeconds / WeaponRechamberProfile.MaxPlaybackRate ) : seconds;
		var scale = profile.AnimationSeconds > 0 ? animation / profile.AnimationSeconds : 1;
		var ready = profile.ReadySeconds * scale;
		var bolt = profile.BoltSeconds > 0 ? profile.BoltSeconds * scale : animation;
		return this with
		{
			Pending = true,
			NeedsBolt = true,
			Active = false,
			FireEndsAt = now + Math.Max( 0, fireInterval ),
			Duration = ready > 0 ? MathF.Min( seconds, ready ) : seconds,
			ScriptDuration = seconds,
			ReadySeconds = ready,
			AnimationDuration = animation,
			BoltSeconds = ready > 0 ? MathF.Min( bolt, ready ) : bolt
		};
	}

	public readonly WeaponRechamberState Tick( double now, bool canAnimate )
	{
		var state = this;
		if ( Active && now >= StartedAt + BoltSeconds ) state.NeedsBolt = false;
		if ( !state.NeedsBolt && now >= StartedAt + Duration ) state.Pending = false;
		if ( !canAnimate )
		{
			if ( Active && state.Pending ) state.Duration = ScriptDuration;
			return state with { Active = false };
		}
		if ( Active ) return state with { Active = now < StartedAt + AnimationDuration };
		if ( !state.NeedsBolt ) return state;
		return now < FireEndsAt ? state : state with
		{
			Active = true,
			StartedAt = now,
			Serial = Serial == int.MaxValue ? 1 : Serial + 1,
			Duration = ReadySeconds > 0 ? MathF.Min( ScriptDuration, ReadySeconds ) : ScriptDuration
		};
	}

	public readonly WeaponRechamberState ReloadFinished( bool empty, bool completed = true ) => empty && completed
		? this with { Pending = false, NeedsBolt = false, Active = false } : this;
}

internal enum WeaponProjectileBehavior
{
	Standard,
	Explosive,
	StickyGrenade,
	MagneticAntiTitan,
	HomingTitan,
	ArcZap
}
