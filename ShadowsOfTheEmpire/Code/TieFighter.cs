using Sandbox;
using Sandbox.Npcs;
using System;

namespace ShadowsOfTheEmpire;

public sealed class TieFighter : MountedNpc, Component.IDamageable, ISupportRadio
{
	[Property] public bool Viper { get; set; }
	SupportRadio radio;
	float ISupportRadio.RadioRange => Live ? 8000 : 0;
	void ISupportRadio.ReceiveReport( GroundContact report )
	{
		if ( Enemy( report.Enemy ) ) radio.Receive( this, report );
	}

	const float S = PcMeshes.Scale, Speed = 400*S;
	internal const float Radius = 10*S, ExitDistance = 4200;
	float departure;
	Component intercept;

	DestroyerPlacement carrier;
	int berth;

	internal void Depart( DestroyerPlacement source, int index, Component contact )
	{
		carrier = source;
		berth = index;
		departure = ExitDistance;
		intercept = contact;
	}
	TieBank bank;
	ModelRenderer view;
	HullCollider hull;
	Component target;
	Vector3 home, heading, patrol, breakPoint;
	float cooldown, scan, groupTime, patrolTime, breakTime, roll, spin, dying, retry;
	SoundHandle pass;
	TieFighter leader, second, third, fourth;
	float advancedAt;
	[Sync( SyncFlags.FromHost )] int Slot { get; set; }
	internal override bool CombatReady => Health > 0 && dying <= 0;
	bool Live => Active && CombatReady && (Viper ? Tags.Has( "xizor" ) : Tags.Has( "imperial" ) && !Tags.Has( "xizor" ));
	public int Shots { get; private set; }

	protected override void OnEnabled()
	{
		base.OnEnabled();
		if ( MountedNpc.IsGameplay( Scene ) && Scene is not PrefabScene ) TieOrdnance.For( Scene );
	}

	protected override void OnStart()
	{
		if ( !MountedNpc.IsGameplay( Scene ) ) return;
		bank = TieBank.Current( Viper );
		view = GetComponent<ModelRenderer>();
		if ( bank == null ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		if ( !Networking.IsHost ) return;
		Health = MaxHealth = 2;
		heading = WorldRotation.Left;
		// Placement aligns the visual bounds with the floor. Lift through
		// clear air to make room for the larger, independent PC cylinder.
		if ( departure == 0 )
		{
			var up = Scene.Trace.Box( bank.Near.Bounds.Size, WorldPosition, WorldPosition + Vector3.Up * (55*S) )
				.IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( !up.StartedSolid ) WorldPosition = up.EndPosition;
		}
		home = WorldPosition;
		hull = GameObject.AddComponent<HullCollider>( false );
		hull.Type = HullCollider.PrimitiveType.Cylinder;
		hull.Radius = Radius;
		hull.Height = 2 * Radius;
		hull.Enabled = true;
		RegisterActor( 0 );
	}

	void Leave()
	{
		if ( leader.IsValid() )
		{
			if ( leader.second == this ) leader.second = null;
			if ( leader.third == this ) leader.third = null;
			if ( leader.fourth == this ) leader.fourth = null;
		}
		leader = null;
		Slot = 0;
	}

	void Disband()
	{
		Leave();
		if ( second.IsValid() ) second.Leave();
		if ( third.IsValid() ) third.Leave();
		if ( fourth.IsValid() ) fourth.Leave();
		second = third = fourth = null;
	}

	// 49B9AF. Slots 1 and 2 fly off the lead. Slot 3 flies off slot 1.
	void Group()
	{
		if ( !Live ) { Disband(); return; }
		if ( Slot != 0 && (!leader.IsValid() || !leader.Live || (leader.WorldPosition-WorldPosition).Length > 8000) ) Leave();
		if ( Slot != 0 || Time.Now < groupTime ) return;
		groupTime = Time.Now + .75f;
		if ( fourth.IsValid() ) { fourth.Leave(); fourth = null; }
		if ( second.IsValid() && third.IsValid() && second.fourth.IsValid() ) return;
		foreach ( var other in Scene.GetAllComponents<TieFighter>() )
		{
			if ( other == this || other.departure > 0 || other.Viper != Viper || !other.Live || other.Slot != 0 || other.second.IsValid() ||
				other.third.IsValid() || other.fourth.IsValid() || other.hull == null ||
				(other.WorldPosition-WorldPosition).Length > 6000 ) continue;
			if ( !second.IsValid() && !third.IsValid() && (other.WorldPosition-WorldPosition).Dot( WorldRotation.Forward ) < 0 )
			{ third = other; other.leader = this; other.Slot = 2; }
			else if ( !second.IsValid() ) { second = other; other.leader = this; other.Slot = 1; }
			else if ( !third.IsValid() ) { third = other; other.leader = this; other.Slot = 2; }
			else if ( !second.fourth.IsValid() ) { second.fourth = other; other.leader = second; other.Slot = 3; }
			else break;
		}
	}

	bool Enemy( Component actor ) => ImperialTargets.Hostile( actor, this ) &&
		!(actor is BaseNpc npc && npc.Faction == Factions.Citizen);

	void Sense()
	{
		if ( target != null && !Enemy( target ) ) { target = null; scan = 0; }
		bool informed = radio.Contact.Current( this );
		if ( Time.Now < scan ) return;
		scan = Time.Now + (Viper ? (target.IsValid() ? .2f : .5f) + Game.Random.Float( 0, .08f ) : .2f);
		float best = 16000;
		Component chosen = null;
		foreach ( var receiver in Scene.GetAllComponents<IDamageable>() )
		{
			if ( receiver is not Component actor || !Enemy( actor ) ) continue;
			var point = ImperialTargets.Center( actor );
			float d = (point-WorldPosition).Length * (actor == target ? .75f : 1);
			if ( Viper && leader.IsValid() && actor != leader.target && d < 16000 ) d *= .8f;
			if ( informed && actor == radio.Contact.Enemy && d < 16000 ) d *= .7f;
			if ( d >= best || !EchoPursuit.Clear( this, WorldPosition, actor, point ) ) continue;
			chosen = actor;
			best = d;
		}
		target = chosen;
		radio.Broadcast( this, chosen );
	}

	Vector3 Station( float dt )
	{
		var at = leader.WorldPosition;
		if ( leader.advancedAt != Time.Now ) at += leader.heading * (Speed*dt);
		return at + leader.WorldRotation * new Vector3( Slot == 1 ? 20 : -20,-20,0 ) * S + Vector3.Up * (20*S);
	}

	Vector3 Goal()
	{
		if ( Time.Now < breakTime ) return breakPoint;
		if ( target.IsValid() )
		{
			var point = ImperialTargets.Center( target );
			var approach = point + Vector3.Up * (point.z > WorldPosition.z + 60*S ? -50*S : 50*S);
			var delta = approach - WorldPosition;
			// At 400 PC/s and 1.2 rad/s a continuous turn settles into a
			// 4000-unit orbit outside the 3000-unit firing gate. Extend the
			// outbound leg before banking back toward a ground contact.
			var flat = delta.WithZ(0);
			if ( delta.LengthSquared < 4500*S*S || flat.Length < 800 ||
				(flat.Length < 5200 && flat.Dot( heading ) <= 0) )
			{
				breakTime = Time.Now + 1.9f;
				breakPoint = WorldPosition + heading.WithZ(0).Normal * 10800 + Vector3.Up * 160;
				return breakPoint;
			}
			return approach;
		}
		if ( intercept.IsValid() ) return ImperialTargets.Center( intercept );
		if ( radio.Contact.Enemy.IsValid() ) return radio.Contact.Point + Vector3.Up * (50*S);
		if ( Time.Now > patrolTime || (patrol-WorldPosition).Length < 1200 )
		{
			var radial = (WorldPosition-home).WithZ(0);
			var dir = radial.Length > 4000 ? -radial.Normal : Rotation.FromYaw( 50 ) * heading.WithZ(0).Normal;
			patrol = home + dir * 5200;
			patrolTime = Time.Now + 3;
		}
		return patrol;
	}

	bool Obstacle( Vector3 direction, float range )
	{
		var hit = Scene.Trace.Sphere( Radius, WorldPosition, WorldPosition + direction * range )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player" ).Run();
		return hit.Hit || hit.StartedSolid;
	}

	void Fly( float dt )
	{
		advancedAt = Time.Now;
		if ( departure > 0 )
		{
			departure = Math.Max( 0, departure - Speed * dt );
			SweepTo( WorldPosition + heading * (Speed*dt) );
			if ( departure == 0 ) home = WorldPosition;
			return;
		}
		var station = leader.IsValid() ? Station( dt ) : default;
		var desired = leader.IsValid() ? (station + leader.heading * 1400 - WorldPosition).Normal : (Goal()-WorldPosition).Normal;
		var flat = heading.WithZ(0).Normal;
		var left = Vector3.Cross( Vector3.Up, flat );
		float turn = Math.Clamp( 3 * left.Dot( desired ), -1, 1 );
		if ( Math.Abs( turn ) < .05f && flat.Dot( desired ) < 0 ) turn = 1;
		if ( flat.Dot( desired ) < 0 ) turn = MathF.CopySign( 1, turn );
		float pitch = Math.Clamp( desired.z-heading.z, -.1f, .1f );
		bool blocked = Obstacle( heading, 4200 );
		if ( blocked )
		{
			if ( leader.IsValid() ) { Disband(); groupTime = Time.Now + 2; }
			// Begin pulling out well ahead of the real hull. Prefer climbing
			// over low obstructions, otherwise turn into the clear side.
			var climb = (flat + Vector3.Up * .65f).Normal;
			if ( Obstacle( climb, 4200 ) )
			{
				turn = Obstacle( (flat + left).Normal, 4200 ) ? -1 : 1;
				pitch = -heading.z;
			}
			else pitch = Math.Clamp( .65f-heading.z, -.75f, .75f );
		}
		var vertical = Vector3.Cross( heading, left ).Normal;
		heading = (heading + left * (1.2f * dt * turn) + vertical * (dt * pitch)).Normal;
		roll += Math.Clamp( -turn*60-roll, -120*dt, 120*dt );
		WorldRotation = Rotation.LookAt( heading ) * Rotation.FromRoll( roll ) * Rotation.FromYaw( -90 );
		var end = WorldPosition + heading * (Speed*dt);
		if ( leader.IsValid() )
		{
			var correction = station - end;
			end += correction.Normal * Math.Min( correction.Length, Speed * .4f * dt );
			if ( correction.Length < 100 )
			{
				heading = leader.heading;
				roll = leader.roll;
				WorldRotation = leader.WorldRotation;
			}
		}
		SweepTo( end );
	}

	void SweepTo( Vector3 end )
	{
		var sweep = Scene.Trace.Sphere( Radius, WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		// The wing is moving in the same simulation step. Its previous
		// frame's cylinders are not stationary obstacles along this sweep.
		var root = leader.IsValid() ? leader : this;
		if ( root.leader.IsValid() ) root = root.leader;
		if ( root != this ) sweep = sweep.IgnoreGameObjectHierarchy( root.GameObject );
		if ( root.second.IsValid() )
		{
			sweep = sweep.IgnoreGameObjectHierarchy( root.second.GameObject );
			if ( root.second.fourth.IsValid() ) sweep = sweep.IgnoreGameObjectHierarchy( root.second.fourth.GameObject );
		}
		if ( root.third.IsValid() ) sweep = sweep.IgnoreGameObjectHierarchy( root.third.GameObject );
		var hit = sweep.Run();
		if ( hit.Hit || hit.StartedSolid )
		{
			TieOrdnance.For( Scene ).Flash( WorldPosition, 1 );
			var other = hit.GameObject;
			if ( other.IsValid() && !other.GetComponentInParent<TieFighter>().IsValid() )
			{
				if ( bank.Crash != null ) Sound.Play( bank.Crash, WorldPosition );
				other.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( 4, GameObject, GameObject )
					{ Position = hit.EndPosition, Origin = WorldPosition, Normal = hit.Normal } );
			}
			Health = 0;
			return;
		}
		WorldPosition = end;
	}

	void Fire( float dt )
	{
		if ( !target.IsValid() ) return;
		var point = ImperialTargets.Center( target );
		var delta = point - WorldPosition;
		if ( delta.LengthSquared >= 250*250*S*S || delta.WithZ(0).Dot( heading.WithZ(0) ) <= 0 ) return;
		if ( cooldown > 0 ) { cooldown -= dt; return; }
		cooldown = Viper ? (Game.Random.Float() <= .6f ? .1f : .4f) : .1f + Game.Random.Float() * .5f;
		var muzzle = WorldPosition - WorldRotation.Up*S;
		if ( !EchoPursuit.Clear( this, muzzle, target, point ) ) return;
		var shot = TieOrdnance.For( Scene ).Aim( (point-muzzle).Normal, Viper );
		if ( shot.Dot( heading ) <= (Viper ? .707f : .8f) ) return;
		Shots++;
		Shoot( muzzle, shot );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Shoot( Vector3 origin, Vector3 shot )
	{
		if ( bank?.Beam == null ) return;
		TieOrdnance.For( Scene ).Launch( GameObject, bank, origin, shot );
		if ( bank.Gun != null )
		{
			var sound = Sound.Play( bank.Gun, origin );
			sound.Volume = .3f + .7f * 22000 / 32700;
			sound.Pitch = (Viper ? Game.Random.Float( 1.5f, 2.5f ) : 1) - .012f * Slot;
		}
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !CombatReady || !hit.Attacker.IsValid() ||
			hit.Attacker.GetComponentInParent<TieFighter>() is {} fighter && fighter.Viper == Viper || hit.Attacker.GetComponent<TieOrdnance>().IsValid() ||
			!float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;
		HitSound();
		Health = Math.Max( 0, Health - (Game.Random.Float() < .5f ? 1 : 2) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HitSound()
	{
		if ( bank?.Hit == null ) return;
		var sound = Sound.Play( bank.Hit, WorldPosition );
		sound.Volume = .3f + .7f * Game.Random.Float( .7f,.9f );
		sound.Pitch = Game.Random.Float( 1.8f,2.2f );
	}

	protected override void BeginPcDeath()
	{
		if ( dying > 0 ) return;
		Disband();
		radio = default;
		target = null;
		dying = 1;
		spin = Game.Random.Float(5,7) * (Game.Random.Float() > .5f ? 1 : -1);
		if ( hull.IsValid() ) hull.Enabled = false;
		Blast( WorldPosition, 3 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Blast( Vector3 at, float scale )
	{
		if ( scale > 1 )
		{
			pass?.Stop();
			pass = null;
			if ( bank?.Death != null )
			{
				var sound = Sound.Play( bank.Death, at );
				sound.Volume = .3f + .7f * Game.Random.Float( .7f,.9f );
				sound.Pitch = Game.Random.Float( .7f,1.2f );
			}
		}
		TieOrdnance.For( Scene ).Flash( at, scale );
	}

	protected override void OnFixedUpdate()
	{
		if ( !view.IsValid() ) return;
		if ( bank?.Near == null && Time.Now >= retry )
		{
			retry = Time.Now + 1;
			bank = TieBank.Current( Viper );
			pass?.Stop();
			pass = null;
		}
		float dt = Time.Delta;
		if ( !Networking.IsHost ) return;
		if ( dying > 0 )
		{
			WorldPosition += heading * (Speed * dt);
			WorldRotation *= Rotation.FromRoll( spin * 57.29578f * dt );
			if ( (dying -= dt) <= 0 )
			{
				Blast( WorldPosition, 1 );
				GameObject.Destroy();
			}
			return;
		}
		if ( bank?.Near == null || hull == null ) return;
		if ( intercept != null && !Enemy( intercept ) ) intercept = null;
		if ( departure > 0 ) { Fly( dt ); return; }
		Group();
		Sense();
		if ( target.IsValid() ) intercept = null;
		Fly( dt );
		if ( Health > 0 ) Fire( dt );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( bank?.Near == null || !view.IsValid() || !Scene.Camera.IsValid() ) return;
		if ( view.Model != bank.Near ) view.Model = bank.Near;
	}

	// A full approach takes about one recording at 400 PC units/s.
	internal const float Hearing = 700*S;
	float lastRange, pitch = 1, gain;
	internal float SamplePass( CameraComponent camera )
	{
		if ( !Active || !camera.IsValid() || Health <= 0 || bank?.Pass == null )
		{
			lastRange = gain = 0;
			return 0;
		}
		float range = (WorldPosition - camera.WorldPosition).Length;
		float dt = Time.Delta;
		float closing = lastRange > 0 && dt > 0 ? Math.Clamp( (lastRange-range) / (Speed*dt), -1, 1 ) : 0;
		lastRange = range;
		float desired = (1 - .012f*Slot) / (1 - .18f*closing);
		pitch += (desired-pitch) * Math.Min( 1, dt*12 );
		float t = Math.Clamp( (Hearing-range) / (Hearing-50*S), 0, 1 );
		gain = (Slot == 0 ? .84f : .32f) * t*t*(3-2*t);
		return gain;
	}

	internal void MixPass( float master )
	{
		if ( gain <= .001f || bank?.Pass == null )
		{
			pass?.Stop( .08f );
			pass = null;
			return;
		}
		if ( pass == null || pass.IsStopped ) pass = Sound.Play( bank.Pass, WorldPosition, fadeInTime: .65f );
		// Apply after squad limiting so crowded flybys get the same reduction.
		pass.Volume = .90f * master * gain;
		pass.Pitch = .80f * pitch;
		pass.Position = WorldPosition;
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) Disband();
		lastRange = gain = 0;
		intercept = null;
		pass?.Stop();
		pass = null;
		target = null;
		radio = default;
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		if ( carrier.IsValid() ) carrier.Retire( berth, GameObject );
		carrier = null;
		intercept = null;
		if ( Networking.IsHost ) Disband();
		pass?.Stop();
		target = null;
		bank = null;
		base.OnDestroy();
	}
}
