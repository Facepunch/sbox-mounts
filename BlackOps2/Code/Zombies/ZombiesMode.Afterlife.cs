namespace BlackOps2;

// Being dead for a while, as in the prison
public sealed partial class ZombiesMode
{
	/// <summary>How long someone can stay: they lose this much each second, and more each time.</summary>
	const float MostMana = 200, ManaPerDeath = 3, ManaPerJump = 6, ManaPerZap = 1;
	const int MostLives = 3, MostLivesTogether = 1;
	const float ZapPause = 0.45f, ZapReach = 256, ZapFacing = 0.6f, ZapHitFacing = 0.94f, ZapFar = 500, WarpLeast = 600, WarpMost = 1200, WarpStun = 3, ManaStep = 0.02f;
	const string GhostHands = "electrocuted_hands_zm", WarpEffect = "maps/zombie_alcatraz/fx_alcatraz_afterlife_zmb_tport", ManaPicture = "hud_zombie_afterlife_meter";
	const uint GhostFog = 2;
	const float ChairTime = 3.2f, ChairReach = 130;

	/// <summary>How often each player can still do it.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Lives { get; set; } = new();
	/// <summary>Everyone who is dead right now, with how much of their time is left from 1 to 0.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, float> Ghosts { get; set; } = new();
	/// <summary>Who sits in which electric chair.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Sitting { get; set; } = new();

	sealed class Ghost
	{
		public float Mana;
		public int Deaths;
		public TimeSince SinceZap = 10, SinceTended = 0;
	}

	readonly Dictionary<Guid, Ghost> _ghosts = [];
	readonly Dictionary<Guid, TimeUntil> _chairs = [];

	internal bool HasAfterlife => Restricts && Map?.Layout is { Shocks.Length: > 0 };
	internal static bool IsGhost( PlayerController player ) => player.IsValid() && Current is { Ghosts.Count: > 0 } mode && mode.Ghosts.ContainsKey( IdOf( player ) );
	internal bool IsMeGhost => Ghosts.Count > 0 && IsGhost( Me );
	int MostLivesNow => IsSolo ? MostLives : MostLivesTogether;
	internal int LivesOf( PlayerController player ) => Lives.TryGetValue( IdOf( player ), out int lives ) ? lives : MostLivesNow;

	static string NameOf( ShockPlan plan ) => $"shock {plan.Id}";
	internal bool IsShocked( ShockPlan plan ) => Phase == RoundPhase.Off || (plan.ForRide ? IsRidePowered : IsOpen( NameOf( plan ) ));
	internal bool IsRidePowered => Phase == RoundPhase.Off || Map?.Layout.Shocks.Where( x => x.ForRide ).ToArray() is not { Length: > 0 } boxes || boxes.Any( x => IsOpen( NameOf( x ) ) );
	/// <summary>The box that a machine hangs on, or null.</summary>
	ShockPlan BoxOf( MachineKind kind ) => Map?.Layout.Shocks.FirstOrDefault( x => x.Machine is not null && x.Machine == kind.Id );

	/// <summary>Leave the body behind.</summary>
	/// <param name="chosen">They wanted to, so they keep their perks.</param>
	/// <param name="free">It doesn't count.</param>
	void Die( PlayerController player, bool chosen, bool free = false )
	{
		var (id, state) = (IdOf( player ), HealthOf( player ));
		if ( Ghosts.ContainsKey( id ) || BagOf( player ) is not { } bag ) return;
		EndHalf( id );
		if ( !chosen ) Count( Downs, player );
		if ( !chosen && Has( player, Perk.Cherry ) ) Shock( player, DownSparkRadius, DownSparkDamage, int.MaxValue, "down" );
		var gear = Save( player );
		if ( !chosen ) gear = gear with { Perks = 0 };
		StopDrinking( id, state );
		Lose( player );
		Blades.Remove( id );
		LoseGrenades( id );
		foreach ( var gun in GunsOf( player ).ToArray() ) bag.Remove( gun );
		state.Guns.Clear();
		state.Held = null;
		if ( !_ghosts.TryGetValue( id, out var ghost ) ) _ghosts[id] = ghost = new();
		ghost.Mana = MostMana;
		ghost.SinceTended = 0;
		if ( !free || ghost.Deaths == 0 ) ghost.Deaths++;
		if ( !free ) Lives[id] = Math.Max( 0, LivesOf( player ) - 1 );
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		OtherHalf.Leave( player, gear, true );
		Ghosts[id] = 1;
		ShowDeath( player, true );
	}

	/// <summary>Back into the body, in time or not.</summary>
	void ComeBack( PlayerController player, OtherHalf half, bool revived )
	{
		var (id, state) = (IdOf( player ), HealthOf( player ));
		Ghosts.Remove( id );
		if ( half.IsValid() )
		{
			Move( player, half.WorldPosition );
			if ( half.Gear is { } gear ) Return( player, gear, Perk.None );
			half.GameObject.Destroy();
		}
		state.SinceHurt = 0;
		ShowDeath( player, false );
		if ( revived )
		{
			state.Safe = SafeTime;
			if ( PlayerHealth.Of( player ) is { } health ) health.SetNow( health.Most );
			if ( IsPlaying ) Count( Revives, player );
			return;
		}
		// Too late, and now for real
		Lives[id] = 0;
		GoDown( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowDeath( PlayerController player, bool dead )
	{
		if ( Current is not { } mode || mode.Me != player ) return;
		HandsView.PutAway();
		mode.Fade( Color.White, 0.25f, 0.9f );
		Mount?.Sounds?.PlayFlat( dead ? "zmb_afterlife_start" : "zmb_afterlife_end" );
	}

	void TendGhosts( PlayerController[] players )
	{
		if ( !HasAfterlife ) return;
		foreach ( var player in players ) if ( !Lives.ContainsKey( IdOf( player ) ) ) Lives[IdOf( player )] = MostLivesNow;
		foreach ( var id in Ghosts.Keys.ToArray() )
		{
			if ( Find( id ) is not { } player || !_ghosts.TryGetValue( id, out var ghost ) )
			{
				Ghosts.Remove( id );
				EndHalf( id );
				continue;
			}
			float step = MathF.Min( ghost.SinceTended, 0.5f );
			ghost.SinceTended = 0;
			var half = HalfOf( id );
			if ( half is null )
			{
				ComeBack( player, null, true );
				continue;
			}
			// It waits while someone helps
			if ( half.Helped > 0 ) continue;
			ghost.Mana -= step * (ManaPerDeath * ghost.Deaths + (player.IsOnGround ? 0 : ManaPerJump));
			half.Left = MathF.Max( 0, ghost.Mana ) / (ManaPerDeath * ghost.Deaths);
			if ( ghost.Mana <= 0 ) ComeBack( player, half, false );
			else if ( Ghosts[id] - ghost.Mana / MostMana > ManaStep ) Ghosts[id] = ghost.Mana / MostMana;
		}
		foreach ( var (id, over) in _chairs.ToArray() )
		{
			if ( !over ) continue;
			_chairs.Remove( id );
			Sitting.Remove( id );
			if ( Find( id ) is { } player && !IsDown( player ) ) Wake( player );
		}
	}

	/// <summary>Every round that they get through gives one back.</summary>
	void AwardLives()
	{
		if ( !HasAfterlife ) return;
		foreach ( var player in Alive( Scene ) ) if ( LivesOf( player ) < MostLivesNow ) Lives[IdOf( player )] = LivesOf( player ) + 1;
	}

	void ForgetGhosts()
	{
		Ghosts.Clear();
		Lives.Clear();
		Sitting.Clear();
		_ghosts.Clear();
		_chairs.Clear();
	}

	[Rpc.Host]
	internal static void TouchWires( PlayerController player )
	{
		if ( Current is not { HasAfterlife: true } mode || !IsFrom( player ) || !mode.IsPlaying || IsDown( player ) || IsGhost( player ) || mode.LivesOf( player ) <= 0 ) return;
		if ( !mode.Map.Layout.Sparks.Any( x => x.Position.Distance( player.WorldPosition ) < DoorReach ) ) return;
		HearAt( "zmb_afterlife_trigger_activate", player.WorldPosition );
		mode.Die( player, true );
	}

	// Lightning from their hands

	RealTimeSince _sinceMyZap = 10;

	/// <summary>Whatever is in front of this player gets a shock.</summary>
	internal void Zap( PlayerController me )
	{
		if ( _sinceMyZap < ZapPause || !IsGhost( me ) ) return;
		_sinceMyZap = 0;
		if ( HandsView.Current( me ) is { } hands ) hands.Go( GunAction.Fire );
		Strike( me, me.EyeTransform.Forward );
	}

	[Rpc.Host]
	static void Strike( PlayerController player, Vector3 way )
	{
		if ( Current is not { } mode || !IsFrom( player ) || !IsGhost( player ) || !mode._ghosts.TryGetValue( IdOf( player ), out var ghost ) || ghost.SinceZap < ZapPause * 0.8f || way.IsNearZeroLength ) return;
		ghost.SinceZap = 0;
		ghost.Mana -= ManaPerZap;
		var eye = player.EyePosition;
		way = way.Normal;
		HearAt( "zmb_afterlife_impact", eye );
		bool Faces( Vector3 at, float least ) => Vector3.Dot( (at - eye).Normal, way ) > least;
		var box = mode.Scene.GetAllComponents<ShockBox>().Where( x => !x.IsOn && x.Middle.Distance( eye ) < ZapReach && (Faces( x.Middle, ZapFacing ) || x.WorldPosition.WithZ( 0 ).Distance( eye.WithZ( 0 ) ) < 70) ).OrderBy( x => x.Middle.Distance( eye ) ).FirstOrDefault();
		if ( box is not null )
		{
			mode.SwitchOn( box.Plan );
			return;
		}
		if ( mode.Scene.GetAllComponents<NumberTube>().Where( x => x.Middle.Distance( eye ) < ZapReach && Faces( x.Middle, ZapFacing ) ).MaxBy( x => Vector3.Dot( (x.Middle - eye).Normal, way ) ) is { } tube )
		{
			mode.TurnTube( tube.Index );
			return;
		}
		var hunter = mode._horde.Where( x => x.Zombie.IsValid() && !x.Zombie.IsDying && x.Zombie.CanSuffer && x.Zombie.WorldPosition.Distance( player.WorldPosition ) < ZapFar && Faces( x.Zombie.WorldPosition + Vector3.Up * 45, ZapHitFacing ) ).OrderBy( x => x.Zombie.WorldPosition.Distance( player.WorldPosition ) ).FirstOrDefault();
		if ( hunter is null ) return;
		var from = hunter.Zombie.WorldPosition;
		// Off to somewhere else, where it stands around for a while
		for ( int i = 0; i < SpawnTries; i++ )
		{
			if ( mode.Scene.NavMesh.GetRandomPoint( from, WarpMost ) is not { } goal || goal.Distance( from ) < WarpLeast || !mode.CanWalk( goal, from ) ) continue;
			hunter.Zombie.Warp( goal );
			ShowWarp( from, goal );
			break;
		}
		hunter.Zombie.Stun( WarpStun );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowWarp( Vector3 from, Vector3 to )
	{
		if ( Current is not { } mode ) return;
		EffectSystem.Play( mode.Scene, WarpEffect, from + Vector3.Up * 40 );
		EffectSystem.Play( mode.Scene, WarpEffect, to + Vector3.Up * 40 );
		Mount?.Sounds?.PlayAt( "zmb_afterlife_zombie_warp_out", from );
		Mount?.Sounds?.PlayAt( "zmb_afterlife_zombie_warp_in", to );
	}

	void SwitchOn( ShockPlan plan )
	{
		if ( IsShocked( plan ) ) return;
		Opened[NameOf( plan )] = true;
		if ( plan.Barrier is { } door ) Opened[door] = true;
		if ( plan.Drop is { } place ) PowerUp.Drop( Scene, place, Game.Random.FromArray( Enum.GetValues<PowerUpKind>().Where( x => x != PowerUpKind.Carpenter ).ToArray() ) );
		// From down at the docks, it comes to whoever called it
		if ( plan.Id.EndsWith( "docks" ) && plan.ForRide && Scene.GetAllComponents<Ride>().FirstOrDefault( x => x.Plan?.Kind == RideKind.Gondola ) is { State: { Stop: 0, Phase: RidePhase.Waits } } gondola ) Set( gondola, RidePhase.Moves );
	}

	/// <summary>Give every box a shock, for testing.</summary>
	internal void ShockAll()
	{
		foreach ( var plan in Map?.Layout.Shocks ?? [] ) SwitchOn( plan );
	}

	// On the computer of whoever died

	readonly Dictionary<SkinnedModelRenderer, Color> _pale = [];

	/// <returns>Whether this player is dead, and can't do anything else.</returns>
	bool ReadGhost( PlayerController me )
	{
		ShowGhosts();
		Glimmer( me, IsGhost( me ) );
		if ( !IsGhost( me ) )
		{
			// Also when a new game begins
			if ( _wasGhost ) HandsView.PutAway();
			_wasGhost = false;
			return false;
		}
		if ( !_wasGhost || HandsView.Current( me ) is null ) HandsView.Show( me, Mount?.GetBlade( GhostHands ), GunAction.Idle, holds: true );
		_wasGhost = true;
		bool helps = ReadHalf( me );
		if ( Input.Pressed( "attack1" ) && !helps ) Zap( me );
		if ( Input.Pressed( CrouchKey ) ) _crouches = true;
		if ( Input.Pressed( UseKey ) ) _buys = helps || ShopOf( me )?.Offer( me ) is not null;
		if ( Input.Pressed( UseKey ) && _buys && !helps ) ShopOf( me )?.Buy( me );
		Silence();
		return true;
	}

	bool _wasGhost;
	PointLight _glimmer;

	/// <summary>Whoever is dead sees a bit in the dark. Only they do.</summary>
	void Glimmer( PlayerController me, bool on )
	{
		if ( !on )
		{
			if ( _glimmer.IsValid() ) _glimmer.GameObject.Destroy();
			_glimmer = null;
			return;
		}
		if ( !_glimmer.IsValid() )
		{
			var thing = new GameObject( true, "Glimmer" ) { NetworkMode = NetworkMode.Never };
			thing.Flags |= GameObjectFlags.NotSaved;
			_glimmer = thing.AddComponent<PointLight>();
			_glimmer.LightColor = new Color( 0.9f, 1.5f, 2.4f );
			_glimmer.Radius = 700;
			_glimmer.Shadows = false;
		}
		_glimmer.WorldPosition = me.EyePosition + me.EyeTransform.Forward * 10;
	}

	/// <summary>Others can see right through them.</summary>
	void ShowGhosts()
	{
		foreach ( var renderer in _pale.Keys.Where( x => !x.IsValid() ).ToArray() ) _pale.Remove( renderer );
		if ( Ghosts.Count == 0 && _pale.Count == 0 ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			bool ghost = IsGhost( player );
			foreach ( var renderer in player.GetComponentsInChildren<SkinnedModelRenderer>( true ) )
			{
				if ( renderer.Tags.Has( "viewmodel" ) || ghost == _pale.ContainsKey( renderer ) ) continue;
				if ( ghost )
				{
					_pale[renderer] = renderer.Tint;
					renderer.Tint = new Color( 0.4f, 0.75f, 1.6f, 0.45f );
				}
				else
				{
					renderer.Tint = _pale[renderer];
					_pale.Remove( renderer );
				}
			}
		}
	}

	const float ManaWidth = 56, ManaHeight = 112, ManaTop = 250;

	/// <summary>How long someone still can be dead, or how often.</summary>
	void DrawLives( Painter hud, GameMount mount, PlayerController me, float right, float bottom, float unit )
	{
		if ( !HasAfterlife ) return;
		var place = new Rect( right - ManaWidth * unit, bottom - (ManaTop + ManaHeight) * unit, ManaWidth * unit, ManaHeight * unit );
		if ( Ghosts.TryGetValue( IdOf( me ), out float left ) )
		{
			Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), new Color( 0.15f, 0.45f, 0.9f, 0.1f ) );
			Shade( hud, place.Grow( 2 * unit ), Color.Black.WithAlpha( 0.6f ) );
			Shade( hud, new Rect( place.Left, place.Bottom - place.Height * left, place.Width, place.Height * left ), new Color( 0.3f, 0.75f, 1, 0.75f ) );
			Picture( hud, mount, ManaPicture, place, Color.White );
			return;
		}
		Write( hud, mount, $"Afterlife {LivesOf( me )}", right, bottom - (ManaTop - 30) * unit, 24 * unit, new Color( 0.5f, 0.85f, 1 ).WithAlpha( LivesOf( me ) > 0 ? 1 : 0.4f ), 1 );
	}

	// The whole screen in one colour

	RealTimeSince _sinceFade = 100;
	(Color Color, float Stays, float Goes) _fade;

	/// <param name="stays">How long nothing else can be seen, and then how long until it's gone.</param>
	internal void Fade( Color color, float stays, float goes )
	{
		_fade = (color, stays, goes);
		_sinceFade = 0;
	}

	void DrawFade()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || _sinceFade > _fade.Stays + _fade.Goes || !Scene.Camera.IsValid() ) return;
		using var hud = Scene.Camera.BeginHud();
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), _fade.Color.WithAlpha( 1 - Math.Clamp( (_sinceFade - _fade.Stays) / MathF.Max( _fade.Goes, 0.01f ), 0, 1 ) ) );
	}

	// Electric chairs

	internal bool IsTaken( int chair ) => Sitting.Count > 0 && Sitting.Any( x => x.Value == chair );
	internal static bool IsSitting( PlayerController player ) => player.IsValid() && Current is { Sitting.Count: > 0 } mode && mode.Sitting.ContainsKey( IdOf( player ) );

	[Rpc.Host]
	internal static void SitDown( PlayerController player, int chair )
	{
		if ( Current is not { IsPlaying: true } mode || !IsFrom( player ) || IsDown( player ) || IsGhost( player ) || IsSitting( player ) || mode.IsTaken( chair ) || mode.Map?.Layout.Chairs is not { } chairs || chair < 0 || chair >= chairs.Length ) return;
		if ( chairs[chair].Counter.Distance( player.WorldPosition ) > ChairReach ) return;
		mode.Sitting[IdOf( player )] = chair;
		mode._chairs[IdOf( player )] = ChairTime;
		Move( player, chairs[chair].At.Position + chairs[chair].At.Rotation.Forward * 22 + Vector3.Up * 4 );
		Face( player, chairs[chair].At.Rotation.Yaw() );
		ShowShock( player, chairs[chair].At );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowShock( PlayerController player, Transform chair )
	{
		if ( Current is not { } mode ) return;
		EffectSystem.Play( mode.Scene, "maps/zombie_alcatraz/fx_alcatraz_elec_chair", chair );
		Mount?.Sounds?.PlayAt( "zmb_quest_electricchair_activate", chair.Position );
		if ( mode.Me == player ) Mount?.Sounds?.PlayFlat( "zmb_electric_chair_2d" );
	}

	/// <summary>Back in the prison, with a body that needs help first.</summary>
	void Wake( PlayerController player )
	{
		if ( Map?.Layout.Starts is not { Length: > 0 } starts ) return;
		var start = Game.Random.FromArray( starts );
		player.WorldPosition = start.Position + Vector3.Up;
		Move( player, player.WorldPosition );
		Face( player, start.Rotation.Yaw() );
		if ( HasAfterlife ) Die( player, true, true );
	}
}
