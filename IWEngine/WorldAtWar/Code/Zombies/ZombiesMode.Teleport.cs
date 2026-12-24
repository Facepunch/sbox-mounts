namespace WorldAtWar;

/// <summary>What the teleporters are up to.</summary>
enum PadPhase { Ready, Counting, Wiring, Warming, Away, Cooling }

// Teleporters by the rules of the original script. The host decides, and every machine shows it with a Teleporters.
public sealed partial class ZombiesMode
{
	const int TripCost = 1500, PadKills = 20, SafeRound = 10, MeanRound = 15, HoundRound = 20, HoundsForTravelers = 4;
	const float LinkTime = 31, WarmTime = 2, RoomTime = 2, CoolTime = 5, WireStep = 0.1f, PresentWait = 2, OftenTime = 60;
	/// <summary>How near the middle of a pad people have to be to come along, and how near an arrival counts as taken.</summary>
	const float PadReach = 176, ArrivalRoom = 16, NukeRange = 300, TalkRange = 64, HelpRange = 130;
	const string NoPresent = "sam_nospawn";

	[Sync( SyncFlags.FromHost )] internal PadPhase Pads { get; private set; }
	/// <summary>The pad that this is about.</summary>
	[Sync( SyncFlags.FromHost )] internal int ActivePad { get; private set; }
	/// <summary>One bit for each pad that has been linked.</summary>
	[Sync( SyncFlags.FromHost )] int Linked { get; set; }
	[Sync( SyncFlags.FromHost )] internal TimeUntil PadsNext { get; private set; }
	/// <summary>Who is in which of the dark rooms.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Travelers { get; set; } = new();

	readonly List<PlayerController> _passengers = [];
	readonly List<(WarZombie Zombie, TimeUntil When)> _doomed = [];
	readonly List<(TimeUntil When, Action Do)> _padPlans = [];
	TimeSince _sinceTrip = 1000;
	bool _oftenTrip, _toldHelp, _toldPack, _landed;

	static TeleportPlan Teleport => Current?.Map?.Layout?.Teleport;
	internal int Links => System.Numerics.BitOperations.PopCount( (uint)Linked );
	internal bool IsLinked( int pad ) => (Linked & 1 << pad) != 0;
	/// <summary>Whether nothing stands between people and the Pack-a-Punch.</summary>
	bool IsPackOpen => Map?.Layout?.Teleport is not { Pads.Length: var pads } || Links >= pads;
	/// <summary>Whether someone is in between two places.</summary>
	internal static bool IsTraveling( PlayerController player ) => player.IsValid() && Current is { Pads: PadPhase.Away } mode && mode.Travelers.ContainsKey( IdOf( player ) ) && (player.IsProxy || !mode._landed);
	/// <summary>Whether a pad is about to take someone along.</summary>
	internal static bool IsNearPad( PlayerController player ) => player.IsValid() && Current is { } mode && Teleport is { } plan && plan.Pads[mode.ActivePad].At.WithZ( 0 ).Distance( player.WorldPosition.WithZ( 0 ) ) < PadReach;

	void ResetPads()
	{
		(Pads, ActivePad, Linked) = (PadPhase.Ready, 0, 0);
		Travelers.Clear();
		_passengers.Clear();
		_doomed.Clear();
		_padPlans.Clear();
		_sinceTrip = 1000;
		(_toldHelp, _toldPack) = (false, false);
	}

	/// <summary>The game's own words for what a key does, without the key.</summary>
	internal static string PadWords( string name, string otherwise )
	{
		var text = Words( name, otherwise );
		int key = text.IndexOf( "&&1" );
		if ( key >= 0 ) text = text[(key + 3)..].Trim();
		if ( text.StartsWith( "to " ) ) text = text[3..];
		int cost = text.IndexOf( '[' );
		return cost > 0 ? text[..cost].Trim() : text;
	}

	/// <param name="pad">The number of a pad, or -1 for the mainframe.</param>
	internal (string Title, int Cost, string Problem)? OfferPad( int pad )
	{
		if ( !HasPower ) return ("", 0, PadWords( "ZOMBIE_FLAMES_UNAVAILABLE", "The power must be activated first" ));
		var link = PadWords( "ZOMBIE_LINK_TPAD", "link the teleport pad to the mainframe" );
		if ( pad < 0 ) return Pads == PadPhase.Counting ? (link, 0, null) : Links == 0 && Pads == PadPhase.Ready ? ("", 0, PadWords( "ZOMBIE_INACTIVE_TPAD", "Need to activate teleport pad" )) : null;
		if ( Pads == PadPhase.Cooling ) return ("", 0, PadWords( "ZOMBIE_TELEPORT_COOLDOWN", "Teleporter is cooling down" ));
		if ( Pads != PadPhase.Ready ) return null;
		return IsLinked( pad ) ? (PadWords( "ZOMBIE_TELEPORT_TO_CORE", "teleport to the mainframe" ), TripCost, null) : (PadWords( "ZOMBIE_POWER_UP_TPAD", "initiate link to the mainframe" ), 0, null);
	}

	void Enter( PadPhase phase, float time ) => (Pads, PadsNext) = (phase, time);

	internal bool UsePad( int pad )
	{
		if ( Teleport is not { } plan ) return false;
		if ( pad < 0 )
		{
			if ( Pads != PadPhase.Counting ) return false;
			Linked |= 1 << ActivePad;
			Enter( PadPhase.Wiring, MathF.Max( 0, plan.Pads[ActivePad].Wire.Length - 1 ) * WireStep );
			if ( IsPackOpen ) TalkNear( "vox_tele_linkall", plan.Core, 0 );
			return true;
		}
		if ( Pads != PadPhase.Ready ) return false;
		ActivePad = pad;
		if ( IsLinked( pad ) ) WarmUp( plan );
		else
		{
			Enter( PadPhase.Counting, LinkTime );
			TalkNear( "vox_tele_count", plan.Pads[pad].At, 3 );
		}
		return true;
	}

	void WarmUp( TeleportPlan plan )
	{
		_oftenTrip = _sinceTrip < OftenTime;
		Enter( PadPhase.Warming, WarmTime );
		Doom( plan.Pads[ActivePad].At, PadKills );
	}

	/// <summary>Kill what's near one after another.</summary>
	void Doom( Vector3 at, int most )
	{
		float wait = 0;
		foreach ( var zombie in Scene.GetAllComponents<WarZombie>().Where( x => !x.IsDying && x.WorldPosition.Distance( at ) < NukeRange ).OrderBy( x => x.WorldPosition.Distance( at ) ).Take( most ).ToArray() )
			_doomed.Add( (zombie, wait += Game.Random.Float( 0.2f, 0.3f )) );
	}

	/// <summary>Whatever the pads do by themselves, on the host.</summary>
	void TendPads()
	{
		foreach ( var step in _padPlans.Where( x => x.When ).ToArray() )
		{
			_padPlans.Remove( step );
			step.Do();
		}
		if ( Teleport is not { } plan ) return;
		foreach ( var doom in _doomed.Where( x => x.When ).ToArray() )
		{
			_doomed.Remove( doom );
			if ( !doom.Zombie.IsValid() || doom.Zombie.IsDying ) continue;
			AnnounceAt( "nuked", doom.Zombie.WorldPosition );
			doom.Zombie.Perish();
		}
		if ( HasPower && IsPlaying ) TellAboutPads( plan );
		if ( Pads == PadPhase.Ready || !PadsNext ) return;
		switch ( Pads )
		{
			case PadPhase.Wiring:
				WarmUp( plan );
				break;
			case PadPhase.Warming:
				Depart();
				break;
			case PadPhase.Away:
				Arrive( plan );
				break;
			default:
				Pads = PadPhase.Ready;
				break;
		}
	}

	void Depart()
	{
		Travelers.Clear();
		_passengers.Clear();
		foreach ( var player in Alive( Scene ).Where( IsNearPad ) )
		{
			// Those who are down go straight to the other side
			if ( !IsDown( player ) ) Travelers[IdOf( player )] = _passengers.Count;
			_passengers.Add( player );
		}
		Enter( PadPhase.Away, RoomTime );
	}

	void Arrive( TeleportPlan plan )
	{
		Doom( plan.Core, int.MaxValue );
		var taken = plan.Arrivals.Select( x => Alive( Scene ).Any( y => !_passengers.Contains( y ) && y.WorldPosition.WithZ( 0 ).Distance( x.Position.WithZ( 0 ) ) < ArrivalRoom ) ).ToArray();
		int next = 0;
		foreach ( var player in _passengers.Where( x => x.IsValid() ) )
		{
			int slot = next++ % taken.Length;
			for ( int i = 0; i < taken.Length && taken[slot]; i++ ) slot = (slot + 1) % taken.Length;
			taken[slot] = true;
			Land( player, plan.Arrivals[slot].Position, plan.Arrivals[slot].Rotation.Yaw(), Game.Random.Int( 0, TripSight.Kinds - 1 ) );
			Talk( player, "vox_tele_sick", 2 );
		}
		Travelers.Clear();
		_passengers.Clear();
		Enter( PadPhase.Cooling, CoolTime );
		bool often = _oftenTrip && IsPackOpen && Round > HoundRound;
		_padPlans.Add( (PresentWait, () =>
		{
			if ( IsPlaying && HasMagic ) GivePresent( plan );
			if ( often && Phase == RoundPhase.Fight ) SetHoundsOn( plan, HoundsForTravelers );
			_sinceTrip = 0;
		}) );
	}

	/// <summary>Something good comes down after a trip, less surely in later rounds.</summary>
	void GivePresent( TeleportPlan plan )
	{
		var kinds = Enum.GetValues<PowerUpKind>().Where( x => x != PowerUpKind.Carpenter || BrokenWindows >= CarpenterWindows ).ToArray();
		PowerUpKind? kind = Game.Random.FromArray( kinds );
		if ( Round > SafeRound && !Alive( Scene ).Any( x => IsDown( x ) ) )
		{
			// The last one is a hound, and later there may be nothing at all
			int pick = Game.Random.Int( 0, kinds.Length );
			bool nothing = Round > MeanRound && Game.Random.Int( 0, 99 ) < (Round - MeanRound) * 5;
			if ( !nothing && pick == kinds.Length && Round >= MeanRound && Phase == RoundPhase.Fight )
			{
				SetHoundsOn( plan, 1 );
				return;
			}
			kind = nothing ? null : pick < kinds.Length ? kinds[pick] : kind;
			// Ammo is worth too much for this
			if ( kind == PowerUpKind.MaxAmmo && Game.Random.Int( 0, 99 ) < (Round - SafeRound) * 5 ) kind = Game.Random.FromArray( kinds );
		}
		ShowStrike( plan.Present );
		_padPlans.Add( (HoundRules.Strike + (kind is null ? 1 : 0), () =>
		{
			if ( kind is { } good ) PowerUp.Drop( Scene, plan.Present, good );
			else Announce( NoPresent );
		}) );
	}

	void SetHoundsOn( TeleportPlan plan, int count )
	{
		for ( int i = 0; i < count; i++ )
			if ( Prey( plan.Hounds ) is { } prey ) _strikes.Add( new( plan.Hounds, prey, HoundRules.Strike + HoundRules.StepOut + i * 0.5f ) );
		ShowStrike( plan.Hounds );
		Announce( NoPresent );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Land( PlayerController player, Vector3 place, float yaw, int sight )
	{
		if ( Current is not { } mode || !player.IsValid() || player.IsProxy ) return;
		// The news that nobody travels any more may come later than this
		mode._landed = true;
		player.WorldPosition = place + Vector3.Up;
		player.GameObject.Transform.ClearInterpolation();
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		player.EyeAngles = new Angles( 0, yaw, 0 );
		mode._sight.Begin( sight );
	}

	/// <summary>Those who are on their way can only look at what's in front of them.</summary>
	void HoldTraveler( PlayerController me )
	{
		if ( Pads != PadPhase.Away ) _landed = false;
		if ( !IsTraveling( me ) || Teleport is not { Rooms.Length: > 0 } plan ) return;
		Input.AnalogMove = Vector3.Zero;
		Input.AnalogLook = Angles.Zero;
		foreach ( var key in new[] { "attack1", "attack2", "reload", "jump", "run", "duck", UseKey, KnifeKey, LethalKey, TacticalKey, MineKey, CrouchKey } ) Input.SetAction( key, false );
		var room = plan.Rooms[Travelers[IdOf( me )] % plan.Rooms.Length];
		// Everyone sees it from the same height
		float up = me.GetComponent<SprintMove>() is { IsUsed: true } move ? move.Stance switch { Stance.Prone => 49, Stance.Crouched => 20, _ => 0 } : 0;
		if ( me.WorldPosition.Distance( room.Position ) > 100 ) me.GameObject.Transform.ClearInterpolation();
		me.WorldPosition = room.Position + Vector3.Up * up;
		if ( me.Body.IsValid() ) me.Body.Velocity = Vector3.Zero;
		me.EyeAngles = new Angles( 0, room.Rotation.Yaw(), 0 );
	}

	/// <summary>Someone may have something to say when they see all this for the first time.</summary>
	void TellAboutPads( TeleportPlan plan )
	{
		if ( _toldHelp && _toldPack ) return;
		foreach ( var player in Alive( Scene ) )
		{
			if ( !_toldHelp && plan.Pads.Any( x => x.Help.Distance( player.WorldPosition + Vector3.Up * 40 ) < HelpRange ) )
			{
				_toldHelp = true;
				Talk( player, "vox_tele_help", 0 );
			}
			else if ( !_toldPack && !IsPackOpen && plan.PackSight.Distance( player.WorldPosition + Vector3.Up * 40 ) < HelpRange )
			{
				_toldPack = true;
				Talk( player, "vox_perk_packa_see", 0 );
			}
		}
	}

	void TalkNear( string line, Vector3 at, float delay )
	{
		foreach ( var player in Alive( Scene ).Where( x => x.WorldPosition.Distance( at ) < TalkRange ) ) Talk( player, line, delay );
	}

	/// <summary>Say one of the lines that a character has for something. The Marines have none.</summary>
	internal void Talk( PlayerController player, string line, float delay )
	{
		if ( CharacterOf( player ) is not (>= Survivor.Dempsey and <= Survivor.Richtofen and var who) || Mount?.Sounds is not { } sounds ) return;
		var lines = Enumerable.Range( 0, 10 ).Select( x => $"plr_{who - Survivor.Dempsey}_{line}_{x}" ).Where( sounds.Has ).ToArray();
		if ( lines.Length > 0 ) _padPlans.Add( (delay, () => Speak( player, Game.Random.FromArray( lines ) )) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Speak( PlayerController player, string line )
	{
		if ( player.IsValid() ) Mount?.Sounds?.Play( line, player.GameObject, Vector3.Up * 60 );
	}

	readonly TripSight _sight = new();

	/// <summary>What a trip does to the eyes of whoever goes on it.</summary>
	void ShowTrip()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !Scene.Camera.IsValid() ) return;
		var me = Me;
		float near = Pads == PadPhase.Warming && IsNearPad( me ) ? Math.Clamp( 1 - PadsNext / WarmTime, 0, 1 ) : 0;
		_sight.Update( Scene.Camera, near );
	}

	const float ClockSize = 144, ClockX = 15, ClockY = 30, ClockRound = 60;

	/// <summary>The stopwatch that everyone sees while a pad waits for its link.</summary>
	void DrawClock( Painter hud, GameMount mount, float unit )
	{
		if ( Pads != PadPhase.Counting ) return;
		var rect = new Rect( ClockX * unit, ClockY * unit, ClockSize * unit, ClockSize * unit );
		Picture( hud, mount, "zombie_stopwatch", rect, Color.White );
		var before = hud.Transform;
		var middle = new Vector3( rect.Center.x, rect.Center.y, 0 );
		hud.Transform = Matrix.CreateTranslation( -middle ) * Matrix.CreateRotation( Rotation.FromYaw( MathF.Max( 0, PadsNext ) / ClockRound * 360 ) ) * Matrix.CreateTranslation( middle ) * before;
		Picture( hud, mount, "zombie_stopwatchneedle", rect, Color.White );
		hud.Transform = before;
		Picture( hud, mount, "zombie_stopwatch_glass", rect, Color.White );
	}
}
