namespace BlackOps2;

public enum FieldKind { Goo, Whirlwind, Fire, Ball, Blizzard }

/// <summary>What some special shots leave behind for a while. The host runs it and everyone shows it.</summary>
[Hide]
public sealed class SpecialField : Component
{
	const float GooRadius = 60, GooHeight = 48, GooTime = 24, GooTimeUpgraded = 36, GooSink = 0.5f;
	const int MostGoo = 8;
	const float Step = 0.2f, BallTime = 4;

	public FieldKind Kind { get => (FieldKind)SentKind; set => SentKind = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentKind { get; set; }
	[Sync( SyncFlags.FromHost )] public int Level { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Better { get; set; }

	GameObject _attacker, _weapon;
	Vector3 _velocity, _start;
	TimeSince _age;
	TimeUntil _next;
	SoundHandle _hum;
	LiveEffect _look;

	float LifeTime => Kind switch { FieldKind.Goo => Better ? GooTimeUpgraded : GooTime, FieldKind.Whirlwind => 3.5f + (Level - 2) * 1.5f, FieldKind.Fire => 5, FieldKind.Ball => BallTime, _ => Level > 2 ? 9 : 6 };
	float Radius => Kind switch { FieldKind.Goo => GooRadius, FieldKind.Whirlwind => Level > 2 ? 250 : 175, FieldKind.Fire => Level > 2 ? 140 : 100, FieldKind.Ball => Level > 2 ? 250 : 150, _ => 175 };

	string Effect => Kind switch
	{
		FieldKind.Goo => "maps/zombie/fx_zmb_goo_splat",
		FieldKind.Whirlwind => "weapon/zmb_staff/fx_zmb_staff_air_ug_impact_miss",
		FieldKind.Fire => "weapon/zmb_staff/fx_zmb_staff_fire_ug_impact_exp_loop",
		FieldKind.Ball => "weapon/zmb_staff/fx_zmb_staff_elec_ug_impact_miss",
		_ => "weapon/zmb_staff/fx_zmb_staff_ice_ug_impact_hit"
	};

	string Hum => Kind switch { FieldKind.Whirlwind => "wpn_airstaff_tornado", FieldKind.Fire => "wpn_firestaff_grenade_loop", FieldKind.Ball => "wpn_lightningstaff_ball", FieldKind.Blizzard => "wpn_waterstaff_storm", _ => null };
	string Arrival => Kind switch { FieldKind.Whirlwind => "wpn_airstaff_tornado_imp", FieldKind.Blizzard => "wpn_waterstaff_storm_imp", _ => null };

	internal static void Create( FieldKind kind, int level, bool better, Vector3 at, GameObject attacker, GameObject weapon, Vector3 velocity = default )
	{
		var scene = Game.ActiveScene;
		if ( kind == FieldKind.Goo )
		{
			var others = scene.GetAllComponents<SpecialField>().Where( x => x.Kind == FieldKind.Goo ).OrderByDescending( x => (float)x._age ).ToArray();
			// Another shot in the same place just keeps it wet
			if ( others.FirstOrDefault( x => x.WorldPosition.Distance( at ) < GooRadius / 3 ) is { } same ) same.GameObject.Destroy();
			else if ( others.Length >= MostGoo ) others[0].GameObject.Destroy();
		}
		var thing = scene.CreateObject( false );
		thing.Name = kind.ToString();
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.WorldPosition = at;
		var field = thing.AddComponent<SpecialField>();
		(field.Kind, field.Level, field.Better, field._attacker, field._weapon, field._velocity, field._start) = (kind, level, better, attacker, weapon, velocity, at);
		thing.Enabled = true;
		thing.NetworkSpawn();
	}

	/// <summary>Whether there is goo on the floor here.</summary>
	internal static bool IsSlippery( Scene scene, Vector3 at ) => scene.GetAllComponents<SpecialField>().Any( x => x.Kind == FieldKind.Goo && x.Covers( at ) );

	bool Covers( Vector3 at ) => (at - WorldPosition).WithZ( 0 ).Length < GooRadius && MathF.Abs( at.z - WorldPosition.z ) < GooHeight;

	protected override void OnStart()
	{
		_age = 0;
		if ( Application.IsDedicatedServer ) return;
		Specials.Mount?.Pictures?.Prepare( Effect );
		Glow();
		if ( Arrival is { } arrival ) Specials.Mount?.Sounds?.PlayAt( arrival, WorldPosition );
		if ( Hum is { } hum ) _hum = Specials.Mount?.Sounds?.Play( hum, GameObject, Vector3.Up * 20 );
	}

	void Glow() => _look = EffectSystem.PlayOn( Scene, Effect, () => this.IsValid() ? new Transform( WorldPosition, Rotation.LookAt( Vector3.Up ) ) : null );

	protected override void OnUpdate()
	{
		// Some only play for a moment
		if ( !Application.IsDedicatedServer && Kind != FieldKind.Goo && _look is { Done: true } && _age < LifeTime - 0.5f ) Glow();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _age > LifeTime )
		{
			if ( Kind == FieldKind.Ball ) Pop();
			GameObject.Destroy();
			return;
		}
		if ( !_velocity.IsNearlyZero() ) Fly();
		if ( !_next ) return;
		_next = Step;
		var center = Kind == FieldKind.Ball ? WorldPosition : WorldPosition + Vector3.Up * 40;
		if ( Kind == FieldKind.Goo )
		{
			foreach ( var zombie in Specials.Near( Scene, center, GooRadius * 2 ) )
				if ( Covers( zombie.WorldPosition ) ) zombie.Slide( Step * 3 );
			return;
		}
		foreach ( var zombie in Specials.Near( Scene, center, Radius ) )
		{
			if ( !Specials.Sees( Scene, center, zombie ) ) continue;
			switch ( Kind )
			{
				case FieldKind.Whirlwind when zombie.Middle.Distance( center ) > 60 && _age < LifeTime - 0.6f:
					zombie.Drag( WorldPosition, 260 );
					break;
				case FieldKind.Whirlwind:
					zombie.Slay( Owner, Tool, WorldPosition + Vector3.Random.WithZ( 0 ) * 60 + Vector3.Down * 60, Doom.Blown, 30000 );
					break;
				case FieldKind.Fire:
					zombie.Burn( Level > 2 ? 600 : 450, 8, Owner, Tool );
					break;
				case FieldKind.Blizzard:
					// It takes a moment for the cold to get into them
					zombie.Freeze( (Level > 2 ? 11500 : 3300) * Step, Owner, Tool, center, Zombie.QuietTag );
					break;
				case FieldKind.Ball:
					Arc( WorldPosition, zombie.Middle + Vector3.Up * 10 );
					zombie.Harm( (Level > 2 ? 3500 : 2500) * Step, Owner, Tool, center, Doom.Shocked, 0, Zombie.QuietTag );
					Specials.Shock( zombie );
					break;
			}
		}
	}

	GameObject Owner => _attacker.IsValid() ? _attacker : null;
	GameObject Tool => _weapon.IsValid() ? _weapon : null;

	void Fly()
	{
		var step = _velocity * Time.Delta;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + step ).Radius( 6 ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip", "player", "npc" ).Run();
		WorldPosition = hit.EndPosition;
		if ( hit.Hit || WorldPosition.Distance( _start ) > (Level > 2 ? 1200 : 800) ) _velocity = 0;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Arc( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer ) return;
		TimeSince since = 0;
		const float time = 0.12f;
		EffectSystem.PlayOn( Scene, "weapon/zmb_staff/fx_zmb_staff_elec_trail_bolt_cheap", () => since < time ? new Transform( Vector3.Lerp( from, to, since / time ), Rotation.LookAt( to - from ) ) : null );
		Specials.Mount?.Sounds?.PlayAt( "wpn_lightningstaff_sizzle", to );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Pop() => Specials.Mount?.Sounds?.PlayAt( "wpn_lightningstaff_ball_explo", WorldPosition );

	protected override void OnDestroy() => _hum?.Stop( 0.3f );
}
