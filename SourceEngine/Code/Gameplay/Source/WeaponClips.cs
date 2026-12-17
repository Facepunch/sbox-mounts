using System;

namespace Source1;

/// <summary>
/// The clips a mounted viewmodel plays, from its activity table with the prefab's clip names as the
/// fallback for untagged models. Shared by the viewmodel and the weapon's gameplay timing.
/// </summary>
sealed record WeaponClips
{
	public string Idle { get; init; }
	public string[] BeltIdle { get; init; } = [];
	public string[] BeltFire { get; init; } = [];

	static string[] BeltClips( ModelSequences sequences, string activity )
	{
		if ( sequences.FindActivity( activity + "_1" ) is null ) return [];
		var clips = new List<string> { sequences.FindActivity( activity + "_EMPTY" ) };
		for ( var i = 1; sequences.FindActivity( $"{activity}_{i}" ) is { } clip; i++ )
			clips.Add( clip );
		return clips.ToArray();
	}
	public string Draw { get; init; }
	public string EmptyIdle { get; init; }
	public string LoweredIdle { get; init; }
	public string Lower { get; init; }
	public string Raise { get; init; }
	public string EmptyDraw { get; init; }
	public string Fire { get; init; }
	public string DryFire { get; init; }
	public string SecondaryFire { get; init; }
	public string SecondaryWindup { get; init; }
	public string[] Recoil { get; init; } = [];
	public string EmptyReload { get; init; }
	public string Reload { get; init; }
	public string ReloadInsert { get; init; }
	public string ReloadInsertLayer { get; init; }
	public string ReloadEnd { get; init; }
	public (string Start, string Insert, string End) EmptyTube { get; init; }
	public string EmptyTubeReady { get; init; }
	public string Pump { get; init; }
	/// <summary>ACT_VM_IDLE_TO_IS, ACT_VM_IS_IDLE, ACT_VM_IS_TO_IDLE and ACT_VM_PRIMARYATTACK_IS: raising, holding, lowering and firing through a sight or scope.</summary>
	public string ZoomEnter { get; init; }
	public string ZoomIdle { get; init; }
	public string ZoomExit { get; init; }
	public string ZoomFire { get; init; }
	/// <summary>ACT_VM_PICKUP: the inspection a weapon plays the first time it is picked up.</summary>
	public string Pickup { get; init; }
	/// <summary>ACT_CROSSBOW_BOLT_BACK: drawing the next bolt after a shot.</summary>
	public string BoltBack { get; init; }
	/// <summary>ACT_VM_RELOAD_LONG, the reload of an empty weapon, and the ACT_GLOCK_SHOOT_RELOAD one of a weapon with a round chambered.</summary>
	public string LongReload { get; init; }
	public string ChamberedReload { get; init; }
	public string Bolt { get; init; }
	public string ThrowWindup { get; init; }
	/// <summary>An ACT_VM_DRYFIRE that fires, Counter-Strike's last round, rather than an empty click.</summary>
	public string LastShot { get; init; }
	public string LastShotLeft { get; init; }
	public string SingleRoundIdle { get; init; }
	/// <summary>A secondary clip authoring three or more shots, Counter-Strike's burst fire.</summary>
	public string Burst { get; init; }
	/// <summary>Primary and secondary clips flash different muzzles, like Counter-Strike's dual Elites.</summary>
	public bool Alternates { get; init; }
	public bool PrimaryFiresRight { get; init; }
	public string AttachSilencer { get; init; }
	public string DetachSilencer { get; init; }
	/// <summary>One shell per insert, inferred from ACT_SHOTGUN_RELOAD_START.</summary>
	public bool Incremental { get; init; }
	/// <summary>An ACT_VM_THROW clip with a throw event; <see cref="Fire"/> is then the release.</summary>
	public bool Throws { get; init; }
	public float? WindupDuration { get; init; }
	public string LowWindup { get; init; }
	public float? LowWindupDuration { get; init; }
	public readonly record struct Release( string Clip, float Delay, float Duration )
	{
		public float UnderhandRedrawTime => Delay + 0.5f;
	}
	public Release PrimaryThrow { get; init; }
	public Release Lob { get; init; }
	public Release Roll { get; init; }

	public static float Duration( Model model, string clip ) => model.AnimationClips().TryGetValue( clip ?? "", out var animation ) ? animation.Duration : 0;

	/// <summary>A model with silencer clips resolves a second set preferring the *_SILENCED activities.</summary>
	public static WeaponClips Resolve( Model model, ViewModel names, string suffix = null )
	{
		var lookup = ModelSequences.Of( model );
		var sequences = lookup.All;
		suffix ??= names.ActivitySuffix;
		string Find( string activity, string fallback ) => (suffix is null ? null : lookup.FindActivity( activity + suffix ))
			?? lookup.FindActivity( activity, fallback );
		SourceModelSequenceData.Event[] Muzzles( string clip ) => sequences.FirstOrDefault( s => s.Name == clip )?.Events.Where( AnimEvents.IsMuzzleFlash ).ToArray() ?? [];
		string MuzzleOf( string clip ) => Muzzles( clip ).Select( e => $"{e.Id} {e.Options}" ).FirstOrDefault();
		var reloadStart = Find( "ACT_SHOTGUN_RELOAD_START", null ) ?? Find( "ACT_VM_RELOAD_START", null );
		var reloadLoop = Find( "ACT_VM_RELOAD_LOOP", null );
		if ( reloadLoop is not null ) reloadStart ??= Find( "ACT_VM_RELOAD", names.Reload );
		var incremental = names.IsIncremental || reloadStart is not null;
		var fire = Find( "ACT_VM_PRIMARYATTACK", names.Fire );
		var draw = Find( "ACT_VM_DRAW", null ) ?? (names.UsesAdditiveActions ? lookup.FindGesture( "ACT_VM_DRAW" ) : null)
			?? Find( "ACT_VM_DEPLOY", names.Draw );
		var release = lookup.Get( Find( "ACT_VM_THROW", null ) );
		var launch = release?.Events.FirstOrDefault( e => e.Id is AnimEvents.WeaponThrow or AnimEvents.WeaponThrow2 or AnimEvents.WeaponThrow3
			|| e.Name == "AE_WPN_PRIMARYATTACK" );
		// Survivor grenades pair a suffixed pull-pin and throw without a release event.
		var pullPin = suffix is null ? null : lookup.Get( lookup.FindActivity( "ACT_VM_PULLPIN" + suffix ) );
		var throws = launch is not null || (release is not null && pullPin is not null);
		var windup = !throws ? null
			: pullPin ?? sequences.FirstOrDefault( s => s.Activity == "ACT_VM_PULLBACK_HIGH" && model.AnimationClips().ContainsKey( s.Name ) )
			?? sequences.FirstOrDefault( s => s.Activity == "ACT_VM_HAULBACK" && s.Events.Any( e => e.Id == AnimEvents.WeaponSequenceFinished )
				&& model.AnimationClips().ContainsKey( s.Name ) );
		float? WindupTime( SourceModelSequenceData sequence )
		{
			if ( sequence is null ) return null;
			var duration = Duration( model, sequence.Name );
			if ( sequence.Events.FirstOrDefault( e => e.Id == AnimEvents.WeaponSequenceFinished ) is not { } ready ) return duration;
			// Source dispatches remaining events at the start of the fade-out.
			var end = sequence.Looping ? duration : MathF.Max( 0, duration - sequence.FadeOut );
			return Math.Clamp( duration * ready.Cycle, 0, end );
		}
		Release ReadRelease( SourceModelSequenceData sequence, SourceModelSequenceData.Event e )
		{
			if ( e is null ) return default;
			var duration = Duration( model, sequence.Name );
			return new( sequence.Name, Math.Clamp( e.Cycle, 0, 1 ) * duration, duration );
		}
		Release AlternateRelease( string activity, int id )
		{
			var sequence = lookup.Get( Find( activity, null ) );
			return ReadRelease( sequence, sequence?.Events.FirstOrDefault( e => e.Id == id ) );
		}
		var lowWindup = throws ? lookup.Get( Find( "ACT_VM_PULLBACK_LOW", null ) ) : null;
		var dryFire = Find( "ACT_VM_DRYFIRE", names.DryFire );
		var lastShot = Muzzles( dryFire ).Length > 0 ? dryFire : null;
		var lastShotLeft = Find( "ACT_VM_DRYFIRE_LEFT", null );
		// The paired pistols put both final live shots on additive dry-fire activities.
		if ( lookup.FindGesture( "ACT_VM_DRYFIRE_LEFT" ) is { } left && Muzzles( left ).Length > 0
			&& lookup.FindGesture( "ACT_VM_DRYFIRE" ) is { } right && Muzzles( right ).Length > 0 )
		{
			lastShotLeft = left;
			lastShot = right;
		}
		var secondaryFire = Find( "ACT_VM_SECONDARYATTACK", names.SecondaryFire );
		var burst = Muzzles( secondaryFire ).Length >= 3 ? secondaryFire : null;
		return new WeaponClips
		{
			Idle = Find( "ACT_VM_IDLE", names.Idle ),
			BeltIdle = BeltClips( lookup, "ACT_VM_IDLE" + suffix ),
			BeltFire = BeltClips( lookup, "ACT_VM_PRIMARYATTACK" + suffix ),
			LoweredIdle = Find( "ACT_VM_IDLE_LOWERED", null ),
			Lower = Find( "ACT_VM_IDLE_TO_LOWERED", null ),
			Raise = Find( "ACT_VM_LOWERED_TO_IDLE", null ),
			Draw = draw,
			EmptyDraw = Find( "ACT_VM_DRAW_EMPTY", null ),
			EmptyIdle = Find( "ACT_VM_IDLE_EMPTY", names.EmptyIdle ) ?? (lookup.Get( "idle_empty" ) is { } empty ? empty.Name : null),
			Fire = throws ? release.Name : Find( "ACT_VM_PULLPIN", fire ),
			DryFire = lastShot is null ? dryFire : null,
			LastShot = Find( "ACT_VM_PRIMARYATTACK_EMPTY", names.LastShot ?? lastShot ),
			LastShotLeft = lastShotLeft,
			SingleRoundIdle = lastShotLeft is null ? null : lookup.FindGesture( "ACT_VM_IDLE_LOWERED" ),
			SecondaryFire = secondaryFire,
			PrimaryFiresRight = lookup.Get( fire )?.Events.Any( e => e.Name == "AE_CL_CREATE_PARTICLE_BRASS" && e.Options?.EndsWith( " shell_r", StringComparison.OrdinalIgnoreCase ) == true ) == true,
			Burst = burst,
			Alternates = burst is null && MuzzleOf( fire ) is { } primary && MuzzleOf( secondaryFire ) is { } other && primary != other,
			AttachSilencer = Find( "ACT_VM_ATTACH_SILENCER", null ),
			DetachSilencer = Find( "ACT_VM_DETACH_SILENCER", null ),
			SecondaryWindup = Find( "ACT_VM_FIDGET", names.SecondaryWindup ),
			Recoil = [.. (names.RecoilStages ?? []).Select( i => Find( $"ACT_VM_RECOIL{i}", fire ) )],
			// Respawn spells it ACT_VM_RELOADEMPTY, and loops its segmented reloads on their own activity.
			EmptyReload = names.UseEmptyReload ? Find( "ACT_VM_RELOAD_EMPTY", null ) ?? Find( "ACT_VM_RELOADEMPTY", null ) : null,
			Reload = throws ? draw : incremental ? reloadStart ?? names.Reload : Find( "ACT_VM_RELOAD", names.Reload ),
			ReloadInsertLayer = reloadLoop is null ? null : Find( "ACT_VM_RELOAD_LOOP_LAYER", null ),
			ReloadInsert = incremental ? reloadLoop ?? Find( "ACT_VM_SEGMENTEDRELOAD_LOOP", null ) ?? Find( "ACT_VM_RELOAD_INSERT", null ) ?? Find( "ACT_VM_RELOAD", names.ReloadInsert ) : names.ReloadInsert,
			ReloadEnd = Find( "ACT_SHOTGUN_RELOAD_FINISH", null ) ?? Find( "ACT_VM_RELOAD_END", null ) ?? Find( "ACT_VM_RELOAD_NOPUMP", names.ReloadEnd ),
			EmptyTube = incremental && names.UseEmptyReload
				? (Find( "ACT_VM_RELOAD_EMPTY_START", null ), Find( "ACT_VM_RELOAD_EMPTY_INSERT", null ), Find( "ACT_VM_RELOAD_EMPTY_PUMP", null ))
				: default,
			EmptyTubeReady = incremental && names.UseEmptyReload ? Find( "ACT_VM_RELOAD_EMPTY_PUMPREADY", null ) : null,
			Pump = Find( "ACT_SHOTGUN_PUMP", names.Pump ),
			ZoomEnter = Find( "ACT_VM_IDLE_TO_IS", null ),
			ZoomIdle = Find( "ACT_VM_IS_IDLE", null ),
			ZoomExit = Find( "ACT_VM_IS_TO_IDLE", null ),
			ZoomFire = Find( "ACT_VM_PRIMARYATTACK_IS", null ),
			Pickup = Find( "ACT_VM_PICKUP", null ),
			BoltBack = Find( "ACT_CROSSBOW_BOLT_BACK", null ),
			LongReload = Find( "ACT_VM_RELOAD_LONG", null ),
			ChamberedReload = Find( "ACT_GLOCK_SHOOT_RELOAD", null ),
			Bolt = Find( "ACT_VM_BOLT", null ),
			ThrowWindup = windup?.Name,
			Incremental = incremental,
			Throws = throws,
			WindupDuration = WindupTime( windup ),
			LowWindup = lowWindup?.Name,
			LowWindupDuration = WindupTime( lowWindup ),
			PrimaryThrow = throws && launch is null ? new( release.Name, 0, Duration( model, release.Name ) ) : ReadRelease( release, launch ),
			Lob = lowWindup is null ? default : AlternateRelease( "ACT_VM_HAULBACK", AnimEvents.WeaponThrow3 ),
			Roll = lowWindup is null ? default : AlternateRelease( "ACT_VM_SECONDARYATTACK", AnimEvents.WeaponThrow2 )
		};
	}
}
