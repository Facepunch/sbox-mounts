using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Share the rig and damage receiver. Only a menu spawn uses Echo pursuit.
[Title( "Imperial Probe Droid" )]
public sealed partial class ProbeDroid : MountedNpc, Component.IDamageable, ISupportRadio
{
	SupportRadio radio;
	float ISupportRadio.RadioRange => patrol == null && Health > 0 && mode != Mode.Dying ? 1800 : 0;
	void ISupportRadio.ReceiveReport( GroundContact report )
	{
		if ( patrol == null ) radio.Receive( this, report );
	}

	const float S = PcMeshes.Scale;
	ProbeStats Stats => ProbeStats.Hoth( 3 );
	[Sync( SyncFlags.FromHost )] float DomeYaw { get; set; }
	internal Component Target { get; private set; }
	internal int Shots { get; private set; }

	ProbeBank bank;
	ModelRenderer body, head;
	HullCollider hull;
	HothBlasters blasts;
	NpcFx.Sequence debris;
	NpcClock fallClock;
	SoundHandle hum;
	Vector3 Facing => WorldRotation * Vector3.Left;
	enum Mode { Idle, Chase, Aim, Attack, Dying }
	Mode mode;
	float timer, reload, remaining;
	float retryAt;
	int sequence, phase = 28, deathTicks;
	bool alerted;
	// DATA04 snowtrooper +132, +140 and +144 (PC units squared).
	const float Sight = 900;
	const float Close = 225;
	const float Far = 2025;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		bank = ProbeBank.Current();
		if ( bank == null ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		body = GetComponent<ModelRenderer>();
		// The prefab supplies a preview. Wave probes have no network renderer:
		// the guest resolves dynamic models from its own bank.
		if ( !body.IsValid() )
		{
			var local = new GameObject( GameObject, true, "Probe body" );
			local.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			body = local.AddComponent<ModelRenderer>();
		}
		body.Model = bank.Body;
		var dome = new GameObject( GameObject, true, "Probe sensor" );
		dome.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		dome.LocalPosition = Vector3.Up * (4*S);
		head = dome.AddComponent<ModelRenderer>();
		head.Model = bank.Head;
		if ( !Networking.IsHost )
		{
			hull = GetComponent<HullCollider>( true );
			return;
		}
		Health = MaxHealth = Stats.Health;
		var assets = SpeederAssets.Current();
		if ( assets == null ) { GameObject.Destroy(); return; }
		blasts = assets.BlastersFor( Scene );
		if ( patrol == null ) WorldPosition += Vector3.Up * bank.Height;
		if ( !hull.IsValid() ) PrepareHull();
		RegisterActor( 0 );
		timer = 1.4366175f;
		if ( bank.Loop != null ) hum = Sound.Play( bank.Loop, WorldPosition );
	}

	internal void PrepareHull()
	{
		hull = GetComponent<HullCollider>( true ) ?? GameObject.AddComponent<HullCollider>( false );
		hull.Type = HullCollider.PrimitiveType.Cylinder;
		hull.Radius = 4*S;
		hull.Height = 12.5f*S;
		hull.Center = Vector3.Down * (1.25f*S);
		hull.Enabled = true;
	}

	void Enter( Mode next )
	{
		mode = next;
		timer = next switch
		{
			Mode.Idle => 1.5f, Mode.Aim => 1.5f + Game.Random.Float(),
			_ => 1 + Game.Random.Float()
		};
		if ( next == Mode.Idle ) { Target = null; alerted = false; }
		if ( next == Mode.Attack ) { sequence = 0; reload = ProbeStats.Delay( 0 ); }
	}

	float IDamageable.Health { get => HitPoints; set => HitPoints = value; }

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !hull.IsValid() || Health <= 0 || hit.Attacker == GameObject ||
			hit.Damage <= 0 || !float.IsFinite( hit.Damage ) ) return;
		NpcFx.VehicleHit( this, hit );
		HitPoints = Math.Max( 0, HitPoints - hit.Damage );
		if ( patrol == null && Health > 0 && mode == Mode.Idle && !ImperialTargets.IgnoredSource( hit.Attacker ) ) { alerted = true; timer = 0; }
	}

	// The probe explodes instead of leaving a body.
	protected override void OnDeath( IDamageable.DeathEvent death ) { }

	protected override void BeginPcDeath()
	{
		radio = default;
		Target = null;
		mode = Mode.Dying;
		hull.Enabled = false;
		head.Enabled = false;
		hum?.Stop();
		hum = null;
		debris = new NpcFx.Sequence( true, 1 );
		Burst();
	}

	void Burst()
	{
		var point = WorldPosition + NpcFx.Scatter( 5, 5 );
		NpcFx.Emit( this, point, Game.Random.Float( 4, 12 ), 0, hoth: true );
		NpcFx.SoundAt( this, 29, point, Game.Random.Float( .375f, .75f ), 32000 );
	}

	void Fall( float dt )
	{
		for ( int count = fallClock.Steps( dt ); count > 0; --count )
		{
			if ( ++deathTicks >= 31 )
			{
				body.Enabled = false;
				if ( patrol != null && patrol.Mission.IsValid() )
					patrol.Mission.Battle?.Retire( patrol.Generation, HothUnit.Probe, patrol.Slot );
				FinishDeath();
				return;
			}
			if ( Game.Random.Int( 0, 3 ) == 0 ) Burst();
			if ( Game.Random.Float() < .5f )
				NpcFx.Emit( this, WorldPosition + NpcFx.Scatter( 5, 5 ), Game.Random.Float( 6, 12 ), .5f, 2, true, NpcFx.Gray( 10, 100 ) );
			if ( debris?.Advance( this, WorldPosition ) == false ) debris = null;
			var end = WorldPosition + Vector3.Down * (13 * S * .02f);
			if ( patrol != null )
			{
				if ( patrol.Mission.IsValid() && patrol.Mission.WorldTransform.PointToLocal( WorldPosition ).z > 0 )
					WorldPosition = end;
				continue;
			}
			var trace = Scene.Trace.Ray( WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( !trace.StartedSolid ) WorldPosition = trace.EndPosition;
		}
	}

	void Fire( Vector3 point )
	{
		sequence = (sequence+1)%9;
		reload = ProbeStats.Delay( sequence );
		var dir = (point - WorldPosition).Normal;
		if ( Facing.Dot( dir ) < .5f || point.Distance( WorldPosition ) > 300*S ) return;
		var muzzle = WorldPosition + dir * (6*S);
		if ( !EchoPursuit.Clear( this, WorldPosition, Target, point ) ) { timer = 0; return; }
		var aim = Rotation.FromYaw( Game.Random.Float(-2,2) ) * Rotation.LookAt( dir )
			* Rotation.FromPitch( Game.Random.Float(-2,2) );
		blasts.Fire( GameObject, muzzle, aim, .5f, Stats.Bolt );
		if ( bank.Shot != null ) Sound.Play( bank.Shot, muzzle ).Pitch = .25f;
		Shots++;
	}

	void Pursue( float dt )
	{
		timer -= dt;
		if ( mode == Mode.Idle && timer > 0 ) return;
		bool scanning = mode == Mode.Idle && !alerted;
		if ( !ImperialTargets.Hostile( Target, this ) )
			Target = EchoPursuit.Select( this, WorldPosition, Facing, Sight, scanning );
		else if ( timer <= 0 && !EchoPursuit.Clear( this, WorldPosition, Target, ImperialTargets.Center( Target ) ) )
			Target = EchoPursuit.Select( this, WorldPosition, Facing, Sight, scanning, Target );
		if ( !ImperialTargets.Hostile( Target, this ) ) { Enter( Mode.Idle ); return; }
		if ( mode == Mode.Idle )
		{
			if ( bank.Alarm != null ) Sound.Play( bank.Alarm, WorldPosition ).Pitch = .25f;
			Enter( Mode.Chase );
		}
		var point = ImperialTargets.Center( Target );
		var delta = point - WorldPosition;
		float distance = delta.LengthSquared / (S*S);
		var flat = delta.WithZ( 0 );
		float dot = EchoPursuit.Turn( this, Facing, flat, mode != Mode.Attack, dt );
		if ( mode == Mode.Chase )
		{
			var flight = (Facing * flat.Length).WithZ( delta.z ).Normal;
			var step = flight * Math.Min( delta.Length, 20*S*dt );
			if ( !EchoPursuit.Advance( this, bank.Body.Bounds, step ) ) timer = 0;
		}
		if ( timer <= 0 )
		{
			if ( mode == Mode.Attack )
			{
				if ( distance > Close ) Enter( Mode.Chase );
				else timer = .1f + Game.Random.Float()*.5f;
			}
			else if ( dot > .98f )
			{
				// The probe may have moved since acquisition. Check again from here.
				if ( EchoPursuit.CanEngage( mode == Mode.Aim, distance, Far ) &&
					EchoPursuit.Clear( this, WorldPosition, Target, point ) ) Enter( Mode.Attack );
				else if ( mode == Mode.Chase && distance > Sight ) Enter( Mode.Aim );
			}
		}
		if ( mode == Mode.Attack && (reload -= dt) <= 0 ) Fire( point );
	}

	protected override void OnFixedUpdate()
	{
		if ( bank == null ) return;
		if ( bank.Body == null || Networking.IsHost && (!blasts.IsValid() || blasts.Source?.Beam == null) )
		{
			if ( Time.Now < retryAt ) return;
			retryAt = Time.Now + 1;
			var next = ProbeBank.Current();
			var assets = Networking.IsHost ? SpeederAssets.Current() : null;
			if ( next == null || Networking.IsHost && assets == null ) return;
			bank = next;
			body.Model = next.Body;
			head.Model = next.Head;
			if ( Networking.IsHost )
			{
				var replacement = assets.BlastersFor( Scene );
				if ( blasts.IsValid() ) blasts.Release();
				blasts = replacement;
				hum?.Stop();
				hum = Health > 0 && next.Loop != null ? Sound.Play( next.Loop, WorldPosition ) : null;
			}
		}
		if ( Networking.IsHost )
		{
			if ( mode == Mode.Dying ) { Fall( Time.Delta ); return; }
			if ( hum != null ) hum.Position = WorldPosition;
			if ( patrol != null )
			{
				PatrolHoth( Time.Delta );
				head.LocalRotation = Rotation.FromYaw( DomeYaw );
				return;
			}
			bool informed = radio.Contact.Current( this );
			if ( informed && mode == Mode.Idle && !Target.IsValid() )
			{
				var enemy = radio.Contact.Enemy;
				if ( EchoPursuit.Clear( this, WorldPosition, enemy, ImperialTargets.Center( enemy ) ) )
				{
					Target = enemy;
					timer = 0;
				}
				else
				{
					var delta = radio.Contact.Point - WorldPosition;
					EchoPursuit.Turn( this, Facing, delta.WithZ( 0 ), true, Time.Delta );
					if ( delta.Length > 12*S )
						EchoPursuit.Advance( this, bank.Body.Bounds, delta.Normal * (20*S*Time.Delta) );
				}
			}
			Pursue( Time.Delta );
			radio.Broadcast( this, Target, recheck: true );
			// 43C3EF. The PC frame clock has a 20 ms minimum.
			remaining += Time.Delta;
			if ( remaining >= .02f )
			{
				remaining %= .02f;
				float sign = phase > 14 ? 1 : -1;
				float dz = ProbeStats.MenuHoverStep( phase );
				EchoPursuit.Advance( this, bank.Body.Bounds, Vector3.Up * (dz*S) );
				DomeYaw += sign * 5;
				if ( --phase == 0 ) phase = 28;
			}
		}
		if ( hull.IsValid() && hull.Enabled != (Health > 0) ) hull.Enabled = Health > 0;
		head.Enabled = Health > 0;
		head.LocalRotation = Rotation.FromYaw( DomeYaw );
	}

	protected override void OnDisabled()
	{
		radio = default;
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		hum?.Stop();
		hum = null;
		Target = null;
		patrol = null;
		bank = null;
		if ( blasts.IsValid() ) blasts.Release();
		blasts = null;
		debris = null;
	}
}
