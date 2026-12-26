namespace BlackOps2;

// What the later perks do: explosions, electricity, leftovers and second chances
public sealed partial class ZombiesMode
{
	const float FlopRadius = 300, FlopDamage = 5000, FlopEdgeDamage = 1000, FlopPause = 0.5f;
	const float LeastSpark = 32, MostSpark = 128, SparkDamage = 1045, DownSparkRadius = 500, DownSparkDamage = 1000, StunTime = 3, SparkMemory = 6;
	const float DropChanceOfVulture = 0.65f;
	const int MostLeftovers = 20;
	const string FlopEffect = "maps/zombie/fx_zmb_phdflopper_exp", ShockEffect = "maps/zombie/fx_zombie_tesla_shock", CherryEffect = "maps/zombie_alcatraz/fx_alcatraz_electric_cherry_";
	/// <summary>How far away the other half of someone wakes up.</summary>
	const float HalfNear = 250, HalfFar = 900;

	[Title( "Perk Limit" ), Group( "Black Ops II" ), Order( -7 )]
	[ConVar( "bo2.perk_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, players can only have four perks at once, like in the original. Turn it off to let them have every perk." )]
	public static bool LimitsPerks { get; set; } = true;

	/// <summary>What someone had before they went down.</summary>
	internal sealed record Gear( (string Name, int Loaded, int Spare)[] Guns, string Held, int Perks, int? Blade, int Lethals, int LethalKind, int? Monkeys );

	Gear Save( PlayerController player )
	{
		var id = IdOf( player );
		var guns = GunsOf( player ).OrderBy( x => x.Slot ).Select( x => (x.GunName, x.Clip1, SpareAmmo( player, x )) ).ToArray();
		return new Gear( guns, (BagOf( player )?.ActiveItem as Gun)?.GunName, Owned.GetValueOrDefault( id ), Blades.TryGetValue( id, out int blade ) ? blade : null,
			Lethals.GetValueOrDefault( id ), LethalKinds.GetValueOrDefault( id ), Monkeys.TryGetValue( id, out int monkeys ) ? monkeys : null );
	}

	/// <summary>Give back what someone had. With the original's rules they lose what they have now.</summary>
	/// <param name="without">The perk that brought them here is used up.</param>
	void Return( PlayerController player, Gear gear, Perk without )
	{
		if ( BagOf( player ) is not { } bag ) return;
		var (id, state) = (IdOf( player ), HealthOf( player ));
		StopDrinking( id, state );
		foreach ( var perk in Perks.All ) if ( perk != without && ((Perk)gear.Perks).HasFlag( perk ) && !Has( player, perk ) ) GivePerk( player, perk );
		if ( gear.Blade is { } blade ) Blades[id] = Math.Max( blade, Blades.GetValueOrDefault( id ) );
		if ( gear.Lethals > 0 ) (LethalKinds[id], Lethals[id]) = (gear.LethalKind, gear.Lethals);
		if ( gear.Monkeys is { } monkeys ) Monkeys[id] = monkeys;
		if ( Restricts && gear.Guns.Length > 0 )
		{
			foreach ( var gun in GunsOf( player ).ToArray() ) bag.Remove( gun );
			state.Guns.Clear();
			state.Held = null;
		}
		Gun held = null;
		foreach ( var (name, loaded, spare) in gear.Guns )
		{
			if ( GunsOf( player ).Any( x => x.GunName == name ) || Give( player, name ) is not { } gun ) continue;
			// Known already, so that it doesn't count as a new one with full ammo
			if ( Restricts )
			{
				gun.Slot = state.Guns.Count;
				state.Guns.Add( gun );
			}
			gun.Clip1 = loaded;
			if ( gun.PrimaryAmmoType is { } ammo ) bag.SetAmmo( ammo, spare );
			if ( name == gear.Held ) held = gun;
		}
		if ( held.IsValid() ) bag.Switch( held );
	}

	/// <summary>What happens to someone who would have died in a round.</summary>
	void Fall( PlayerController player )
	{
		if ( IsGhost( player ) ) return;
		if ( HasAfterlife && LivesOf( player ) > 0 ) Die( player, false );
		else if ( Has( player, Perk.WhosWho ) ) Split( player );
		else GoDown( player );
	}

	// PhD Flopper

	/// <summary>Someone landed after a dive from high up.</summary>
	[Rpc.Host]
	internal static void Flop( PlayerController player )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( !Has( player, Perk.Flopper ) || IsDown( player ) || mode.HealthOf( player ) is not { } state || state.SinceFlop < FlopPause ) return;
		state.SinceFlop = 0;
		Blasts.Hurt( FlopRadius, FlopDamage, FlopEdgeDamage, player.WorldPosition + Vector3.Up * 12, player.GameObject, player.GameObject, player.GameObject, 0 );
		ShowFlop( player.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowFlop( Vector3 place )
	{
		if ( Current is not { } mode ) return;
		if ( EffectSystem.Play( mode.Scene, FlopEffect, place + Vector3.Up * 4, Vector3.Up ) is null ) BlastEffect.Show( mode.Scene, place, Vector3.Up, null );
		Mount?.Sounds?.PlayAt( "zmb_phdflop_explo", place );
	}

	/// <summary>Whether this kind of damage does nothing to someone.</summary>
	static bool Shrugs( PlayerController player, DamageInfo damage ) => Has( player, Perk.Flopper ) && (damage.Tags.Contains( "explosion" ) || damage.Tags.Contains( "fall" ));

	// Electric Cherry

	/// <summary>Someone started to reload.</summary>
	/// <param name="left">How full the magazine still is, from 0 to 1.</param>
	[Rpc.Host]
	internal static void Spark( PlayerController player, float left )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( !Has( player, Perk.Cherry ) ) return;
		left = Math.Clamp( left, 0, 1 );
		var state = mode.HealthOf( player );
		// Doing it over and over reaches fewer of them each time
		state.Sparks = state.SinceSpark < SparkMemory ? state.Sparks + 1 : 1;
		state.SinceSpark = 0;
		int most = state.Sparks switch { 1 => int.MaxValue, 2 => 8, 3 => 4, 4 => 2, _ => 0 };
		if ( most > 0 ) mode.Shock( player, MathX.Lerp( MostSpark, LeastSpark, left ), MathX.Lerp( SparkDamage, 1, left ), most, left > 0.67f ? "sm" : left > 0.33f ? "player" : "lg" );
	}

	void Shock( PlayerController player, float radius, float damage, int most, string size )
	{
		ShowSpark( player, size );
		foreach ( var zombie in Scene.GetAllComponents<Zombie>().Where( x => !x.IsDying && x.WorldPosition.Distance( player.WorldPosition ) < radius ).OrderBy( x => x.WorldPosition.Distance( player.WorldPosition ) ).Take( most ).ToArray() )
		{
			ShowShock( zombie );
			zombie.Stun( StunTime );
			((Component.IDamageable)zombie).OnDamage( new DamageInfo { Damage = damage, Attacker = player.GameObject, Weapon = player.GameObject, Origin = player.WorldPosition, Position = zombie.EyePosition } );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowSpark( PlayerController player, string size )
	{
		if ( !player.IsValid() ) return;
		EffectSystem.Play( player.Scene, CherryEffect + size, player.WorldPosition + Vector3.Up * (size == "down" ? 4 : 30), Vector3.Up );
		Mount?.Sounds?.PlayAt( "zmb_cherry_explode", player.WorldPosition + Vector3.Up * 30 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowShock( Zombie zombie )
	{
		if ( zombie.IsValid() ) EffectSystem.PlayOn( zombie.Scene, ShockEffect, () => zombie.IsValid() && !zombie.IsDying ? new Transform( zombie.WorldPosition + Vector3.Up * 45, Rotation.LookAt( Vector3.Up ) ) : null );
	}

	// Vulture Aid

	/// <summary>Zombies can't smell someone who stands in the stink of another one.</summary>
	internal static bool IsHidden( GameObject thing ) => IsIgnored( thing ) || IsAway( PlayerFrom( thing ) ) || Current is { } mode && PlayerFrom( thing ) is { } player && Has( player, Perk.Vulture ) && mode.StinkAt( player ) is not null;

	/// <summary>Somewhere zombies can't do anything to them.</summary>
	internal static bool IsAway( PlayerController player ) => IsGhost( player ) || IsAboard( player ) || IsSitting( player );

	Leftover StinkAt( PlayerController player ) => Scene.GetAllComponents<Leftover>().FirstOrDefault( x => x.Kind == LeftoverKind.Stink && x.Reaches( player ) );

	void LeaveSomething( PlayerController player, Vector3 position )
	{
		if ( !Has( player, Perk.Vulture ) || Game.Random.Float() > DropChanceOfVulture || Scene.GetAllComponents<Leftover>().Count() >= MostLeftovers ) return;
		var kind = (LeftoverKind)Game.Random.Int( 0, 2 );
		if ( kind == LeftoverKind.Points && !IsPlaying ) kind = LeftoverKind.Ammo;
		Leftover.Place( Scene, position, kind, Guid.Empty );
	}

	/// <summary>Someone walked over something that only they know the use of.</summary>
	/// <returns>Whether they took it.</returns>
	internal bool TakeLeftover( PlayerController player, Leftover thing )
	{
		switch ( thing.Kind )
		{
			case LeftoverKind.Points:
				if ( !IsPlaying ) return false;
				Pay( player, Game.Random.Int( 1, 4 ) * 5 );
				return true;
			case LeftoverKind.Ammo:
				if ( BagOf( player )?.ActiveItem is not Gun { PrimaryAmmoType: { } ammo } gun || SpareAmmo( player, gun ) >= ammo.MaxReserve ) return false;
				BagOf( player ).SetAmmo( ammo, Math.Min( ammo.MaxReserve, SpareAmmo( player, gun ) + Math.Max( 1, (int)MathF.Ceiling( gun.ClipMaxSize * Game.Random.Float( 0.1f, 0.25f ) ) ) ) );
				return true;
			case LeftoverKind.Grave:
				if ( HealthOf( player ).Grave is not { } gear ) return true;
				HealthOf( player ).Grave = null;
				Return( player, gear, Perk.Tombstone );
				return true;
		}
		return false;
	}

	// Tombstone Soda

	/// <summary>Leave someone's things where they died.</summary>
	void Bury( PlayerController player, Vector3 place )
	{
		foreach ( var old in Scene.GetAllComponents<Leftover>().Where( x => x.Kind == LeftoverKind.Grave && x.OwnerId == IdOf( player ) ).ToArray() ) old.GameObject.Destroy();
		Leftover.Place( Scene, place, LeftoverKind.Grave, IdOf( player ) );
	}

	// Who's Who

	/// <summary>Someone wakes up somewhere else, while their body waits for them to come and help it.</summary>
	void Split( PlayerController player )
	{
		var (id, state) = (IdOf( player ), HealthOf( player ));
		EndHalf( id );
		if ( IsPlaying ) Count( Downs, player );
		if ( Has( player, Perk.Cherry ) ) Shock( player, DownSparkRadius, DownSparkDamage, int.MaxValue, "down" );
		var gear = Save( player );
		if ( !Restricts ) gear = gear with { Guns = [] };
		StopDrinking( id, state );
		Lose( player );
		Blades.Remove( id );
		LoseGrenades( id );
		if ( Restricts && BagOf( player ) is { } bag )
		{
			foreach ( var gun in GunsOf( player ).ToArray() ) bag.Remove( gun );
			state.Guns.Clear();
			state.Held = null;
			Give( player, StartingGun );
		}
		OtherHalf.Leave( player, gear );
		state.Safe = SafeTime;
		state.SinceHurt = 0;
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		Move( player, PlaceAwayFrom( player.WorldPosition ) );
		ShowSplit( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowSplit( PlayerController player )
	{
		if ( Current is not { } mode || mode.Me != player ) return;
		HandsView.PutAway();
		Mount?.Sounds?.PlayFlat( "evt_laststand_in" );
	}

	Vector3 PlaceAwayFrom( Vector3 from )
	{
		Vector3? best = null;
		for ( int i = 0; i < SpawnTries && Scene.NavMesh.IsEnabled; i++ )
		{
			if ( Scene.NavMesh.GetRandomPoint( from, HalfFar ) is not { } place || place.Distance( from ) < HalfNear || !CanWalk( place, from ) ) continue;
			// Best where nobody is waiting already
			if ( !Scene.GetAllComponents<Zombie>().Any( x => !x.IsDying && x.WorldPosition.Distance( place ) < HalfNear ) ) return place;
			best ??= place;
		}
		return best ?? from;
	}

	OtherHalf HalfOf( Guid id ) => Scene.GetAllComponents<OtherHalf>().FirstOrDefault( x => x.OwnerId == id );

	void EndHalf( Guid id )
	{
		if ( HalfOf( id ) is { } half ) half.GameObject.Destroy();
	}

	/// <summary>The body got help in time.</summary>
	internal void Rejoin( OtherHalf half )
	{
		if ( half.IsSpirit )
		{
			if ( Find( half.OwnerId ) is { } spirit ) ComeBack( spirit, half, true );
			else half.GameObject.Destroy();
			return;
		}
		if ( Find( half.OwnerId ) is { } player && half.Gear is { } gear && !IsDown( player ) )
		{
			Return( player, gear, Perk.WhosWho );
			if ( PlayerHealth.Of( player ) is { } health ) health.SetNow( health.Most );
			HealthOf( player ).Safe = SafeTime;
			if ( IsPlaying ) Count( Revives, player );
			ShowUp( player );
		}
		half.GameObject.Destroy();
	}

	OtherHalf HalfHere( PlayerController me ) => IsDown( me ) ? null : Scene.GetAllComponents<OtherHalf>().FirstOrDefault( x => x.IsNear( me ) );

	OtherHalf _joining;

	/// <summary>Help the body for as long as the key is held.</summary>
	/// <returns>Whether the key is taken.</returns>
	bool ReadHalf( PlayerController me )
	{
		var near = HalfHere( me );
		bool holds = Input.Down( "use" ) || Restricts && Input.Down( UseKey );
		var wanted = near.IsValid() && holds && !IsDrinking( me ) ? near : null;
		if ( wanted != _joining )
		{
			if ( _joining.IsValid() ) _joining.Help( me, false );
			_joining = wanted;
			if ( wanted.IsValid() )
			{
				wanted.Help( me, true );
				if ( !IsGhost( me ) ) HandsView.Show( me, Mount?.GetBlade( Syringe ), GunAction.Raise, wanted.TimeFor( me ) );
			}
			else if ( !IsGhost( me ) ) HandsView.PutAway();
		}
		return near.IsValid() && holds;
	}

	/// <summary>Nothing stays behind for a new game.</summary>
	void ForgetLeftovers()
	{
		foreach ( var thing in Scene.GetAllComponents<Leftover>().ToArray() ) thing.GameObject.Destroy();
		foreach ( var half in Scene.GetAllComponents<OtherHalf>().ToArray() ) half.GameObject.Destroy();
	}

	// On the screen

	const float SightRange = 3000, SightNear = 130, SightSize = 34;

	/// <summary>What the perks let someone see: machines through walls, and where their own things are.</summary>
	void DrawPerks()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || IsMenuOpen || _debugOpen || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() || Me is not { } me ) return;
		var half = HalfOf( IdOf( me ) );
		var grave = Scene.GetAllComponents<Leftover>().FirstOrDefault( x => x.Kind == LeftoverKind.Grave && x.OwnerId == IdOf( me ) );
		bool sees = Has( me, Perk.Vulture );
		if ( !sees && half is null && grave is null ) return;
		using var hud = Scene.Camera.BeginHud();
		float unit = Screen.Height / ScreenHeight;
		if ( sees ) DrawSights( hud, mount, me, unit );
		if ( sees && StinkAt( me ) is not null ) Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), new Color( 0.25f, 0.5f, 0.05f, 0.18f ) );
		if ( grave is not null && !IsDown( me ) ) DrawMark( hud, mount, Perks.Icon( Perk.Tombstone ), grave.WorldPosition + Vector3.Up * 20, Color.White, $"{MathF.Ceiling( grave.Left ):0}", unit );
		if ( half is null ) return;
		if ( !half.IsSpirit ) Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), new Color( 0.1f, 0.35f, 0.7f, 0.14f ) );
		DrawMark( hud, mount, ReviveIcon, half.WorldPosition + Vector3.Up * IconHeight, Color.Lerp( new Color( 1, 0.1f, 0 ), new Color( 1, 0.8f, 0.1f ), half.Left / OtherHalf.LastsFor ), $"{MathF.Ceiling( half.Left ):0}", unit );
		if ( !half.IsNear( me ) ) return;
		float y = Screen.Height * 0.7f;
		if ( half.Helped <= 0 )
		{
			Press( hud, mount, Restricts ? UseKey : "use", " to revive yourself", y, unit, "Hold " );
			return;
		}
		Write( hud, mount, "Reviving yourself", Screen.Width / 2, y - 20 * unit, 26 * unit, Color.White, 0.5f );
		var bar = new Rect( Screen.Width / 2 - BarWidth / 2 * unit, y, BarWidth * unit, BarHeight * unit );
		Shade( hud, bar.Grow( 2 * unit ), Color.Black.WithAlpha( 0.7f ) );
		Shade( hud, bar with { Width = bar.Width * MathF.Min( 1, half.Helped ) }, Color.White );
	}

	void DrawMark( Painter hud, GameMount mount, string picture, Vector3 place, Color color, string text, float unit )
	{
		var at = MarkAt( place, MarkEdge * unit );
		Picture( hud, mount, picture, new Rect( at.x - MarkSize / 2 * unit, at.y - MarkSize / 2 * unit, MarkSize * unit, MarkSize * unit ), color );
		Write( hud, mount, text, at.x, at.y + (MarkSize / 2 + 10) * unit, 20 * unit, Color.White, 0.5f );
	}

	void DrawSights( Painter hud, GameMount mount, PlayerController me, float unit )
	{
		var camera = Scene.Camera;
		var things = Scene.GetAllComponents<Machine>().Where( x => x.Kind is not null ).Select( x => (Place: x.WorldPosition + Vector3.Up * (x.Kind.Hangs ? 0 : x.Kind.Surprises ? 30 : 60), Picture: x.Kind.Perk != Perk.None ? Perks.Icon( x.Kind.Perk ) : null, Text: x.Kind.Surprises ? "?" : x.Kind.Title) )
			.Concat( Scene.GetAllComponents<PowerUp>().Select( x => (x.WorldPosition, (string)null, x.Name) ) );
		foreach ( var (place, picture, text) in things )
		{
			float distance = place.Distance( camera.WorldPosition );
			if ( distance is < SightNear or > SightRange || Vector3.Dot( place - camera.WorldPosition, camera.WorldRotation.Forward ) <= 0 ) continue;
			var at = camera.PointToScreenPixels( place );
			float size = MathX.Lerp( SightSize, SightSize * 0.55f, distance / SightRange ) * unit, alpha = MathX.Lerp( 0.9f, 0.45f, distance / SightRange );
			if ( picture is not null ) Picture( hud, mount, picture, new Rect( at.x - size / 2, at.y - size / 2, size, size ), Color.White.WithAlpha( alpha ) );
			else Write( hud, mount, text, at.x, at.y, size * 0.75f, new Color( 0.75f, 1, 0.45f ).WithAlpha( alpha ), 0.5f );
		}
	}
}
