using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

[Title( "Gall patrol droid" )]
public sealed partial class GallPatrol : MountedNpc, Component.IDamageable, Component.ICollisionListener
{
	const float Unit = PcMeshes.Scale, Step = .02f;
	[Property, Sync( SyncFlags.FromHost )] public int Index { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int Level { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Campaign { get; set; }
	public EchoEncounter Encounter { get; set; }
	// Keep the authored scene link for loading. Local map roots have no network identity.
	[Property] public EchoEncounter SourceEncounter { get => GameObject.Network.Active ? null : Encounter; set => Encounter = value; }
	// Head yaw and elevation, scanner and arm. Root travel uses the map transform.
	[Sync( SyncFlags.FromHost )] Vector4 Pose { get; set; }
	LevelData.Patrol data;
	GameObject[] joints;
	HullCollider hull;
	SoundHandle hum;
	NpcClock clock;
	Vector3 position;
	float heading, timer, scanGoal, bobPhase, reload, retarget;
	bool awake, moving;
	int waypoint;
	internal Component Target { get; private set; }
	internal int Shots { get; private set; }
	internal override bool CombatReady => awake && Encounter.IsValid() && Encounter.CombatPlayer.IsValid() && AreaActive;
	bool Has( int flag ) => (data.Flags & flag) != 0;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		BindPatrol();
	}

	void BindPatrol()
	{
		if ( Networking.IsHost && !Encounter.IsValid() ) return;
		if ( City || Freighter )
		{
			if ( FootLevel.For( Level )?.Patrols?[Index] is not {} entry ) return;
			BindSewer( entry );
		}
		else
		{
			data = EchoBase.Patrol( Level, Campaign, Index );
			if ( data == null ) return;
			joints = data.Model.Attach( GameObject, true, patrol: true );
		}
		BindHull();
		if ( !Networking.IsHost ) return;
		position = data.Start;
		if ( City || Freighter ) position.z -= Wave( bobPhase ) * data.Bob;
		heading = data.Heading;
		timer = data.Delay;
		Health = MaxHealth = data.Health;
		RegisterActor( (data.Top + data.Bottom) * .5f * Unit );
	}

	void BindHull()
	{
		hull = GameObject.GetComponent<HullCollider>( true ) ?? GameObject.AddComponent<HullCollider>( false );
		hull.Type = HullCollider.PrimitiveType.Cylinder;
		hull.Radius = data.Radius * Unit;
		hull.Center = Vector3.Up * ((data.Bottom + data.Top) * .5f * Unit);
		hull.Height = (data.Top - data.Bottom) * Unit;
		hull.Enabled = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( data == null && !Networking.IsHost ) BindPatrol();
		if ( joints == null ) return;
		if ( (City || Freighter) && !Networking.IsHost )
		{
			if ( !Encounter.IsValid() || !Encounter.Motion.IsValid() ||
				!Encounter.Motion.Read( Dfob, out var sample, GameObject ) ) return;
			if ( Freighter ? sample.w == -1000 : sample.w < 0 )
			{
				hull.Enabled = false;
				joints[0].Enabled = false;
				return;
			}
			Pose = sample;
			ApplyPose();
			return;
		}
		if ( Health <= 0 )
		{
			if ( hull.IsValid() ) hull.Enabled = false;
			if ( joints[0].Enabled ) joints[0].Enabled = false;
			return;
		}
		if ( Networking.IsHost )
		{
			if ( !Encounter.IsValid() || !Encounter.CombatPlayer.IsValid() || !AreaActive )
			{
				if ( awake && Encounter.IsValid() && (City || Freighter) )
				{
					Target = null;
					retarget = 0;
				}
				else if ( awake ) Sleep();
				return;
			}
			int steps = clock.Steps( Time.Delta );
			for ( int i = 0; i < steps; i++ ) StepActor();
			if ( !awake ) return;
		}
		ApplyPose();
		if ( (City || Freighter) && Encounter.IsValid() && Encounter.Motion.IsValid() )
			Encounter.Motion.Record( Dfob, Freighter ? Pose : new Vector4( Pose.x, Pose.y, Pose.z, 0 ), LocalTransform );
	}

	void ApplyPose()
	{
		var pose = Pose;
		// 403CD3 updates the kind-zero scanner independently of its firing matrix.
		if ( joints.Length == 2 && data.Kind == 0 )
		{
			if ( joints[1].IsValid() ) joints[1].LocalRotation = Rotation.FromYaw( pose.z );
			return;
		}
		if ( joints[1].IsValid() ) joints[1].LocalRotation = Rotation.FromYaw( pose.x ) * Rotation.FromRoll( pose.y );
		if ( joints.Length == 2 ) return;
		if ( joints[2].IsValid() ) joints[2].LocalRotation = Rotation.FromYaw( pose.z );
		if ( joints[3].IsValid() ) joints[3].LocalRotation = Rotation.FromRoll( pose.w );
		for ( int i = 4; i <= 5; i++ )
			if ( joints[i].IsValid() ) joints[i].LocalRotation = Rotation.FromRoll( -pose.w * data.Ratio );
	}

	void Sleep()
	{
		awake = moving = false;
		Target = null;
		retarget = 0;
		timer = data.Delay;
		hum?.Stop();
		hum = null;
	}

	// 402C60 and 402E9F. Only Humn can open the campaign gate. The
	// second range check is made when a waypoint pause expires.
	void StepActor()
	{
		var player = Encounter.CombatPlayer;
		if ( !City ) timer -= Step;
		if ( City )
		{
			if ( !SewerState( player ) ) return;
		}
		else if ( !awake )
		{
			if ( timer > 0 ) return;
			timer = Freighter ? .5f : data.Delay;
			if ( ImperialTargets.IgnorePlayers || WorldPosition.Distance( player.WorldPosition ) > data.Wake * Unit ) return;
			awake = true;
			timer = 0;
		}
		else if ( !moving && timer <= 0 )
		{
			if ( WorldPosition.Distance( player.WorldPosition ) >= data.Sleep * Unit ) { Sleep(); return; }
			moving = true;
			timer = data.Travel * (Has( 0x40 ) ? 2 : 1);
			if ( Has( 0x40 ) ) Encounter.PatrolSound( 24, WorldPosition, .5f, 18000 );
		}
		else if ( moving && Has( 0x100 ) && timer <= 0 ) Pause( data.Pause * 1.5f );
		else if ( moving && data.Kind == 1 && timer <= 2 )
		{
			if ( timer <= 0 ) timer = Encounter.Roll() * 6 + 15;
			hum ??= Encounter.PatrolSound( 52, WorldPosition, 1, 18000 );
		}

		var pose = Pose;
		Travel( ref pose );
		if ( hum != null ) hum.Position = WorldPosition;
		if ( (retarget -= Step) <= 0 || !Target.IsValid() ||
			ImperialTargets.Ignored( Target ) || (Target != player && !ImperialTargets.Hostile( Target, this )) )
		{
			retarget = .2f;
			float range = data.Wake * Unit;
			Target = ImperialTargets.Nearest( this, WorldPosition + Vector3.Up * (1.5f * Unit),
				Vector3.Zero, -1, range * range, true ) ?? (ImperialTargets.IgnorePlayers ? null : player);
		}
		if ( !Target.IsValid() ) { Pose = pose; return; }
		var point = TargetPoint;
		Aim( ref pose, point );
		Attack( ref pose, point );
		Pose = pose;
	}

	// Knok (403DB7). Contact interrupts travel and starts a one-second rest.
	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || data == null || Health <= 0 || !Encounter.IsValid() ||
			!Encounter.CombatPlayer.IsValid() || !AreaActive ) return;
		var other = collision.Other.GameObject;
		if ( !other.IsValid() ) return;
		bool playerContact = !ImperialTargets.IgnorePlayers && other.GetComponentInParent<PlayerController>() == Encounter.CombatPlayer;
		if ( !playerContact && !(awake && other.GetComponentInParent<MountedNpc>() is { CombatReady: true }) ) return;
		awake = true;
		Pause( 1 );
	}

	void Pause( float duration )
	{
		moving = false;
		timer = duration;
	}

	static float Wrap( float value )
	{
		while ( value > 180 ) value -= 360;
		while ( value < -180 ) value += 360;
		return value;
	}

	static float Bearing( Vector3 delta ) => MathF.Atan2( -delta.x, delta.y ) * (180 / MathF.PI);
	static float Wave( float degrees ) => MathF.Sin( degrees * (MathF.PI / 180) );

	// 403101–40354C. The travel coordinates exclude the vertical oscillation.
	void Travel( ref Vector4 pose )
	{
		if ( moving )
		{
			var delta = data.Path[waypoint] - WorldPosition / Unit;
			if ( delta.Length < data.Arrival )
			{
				waypoint = (waypoint + 1) % 3;
				Pause( data.Pause * 1.5f );
			}
			else position += delta.Normal * (data.Speed * Step);
		}
		if ( Has( 0x80 ) )
		{
			float goal = Bearing( data.Path[waypoint] - WorldPosition / Unit );
			heading = Wrap( heading + Wrap( goal - heading ) * (2 * Step) );
			WorldRotation = Rotation.FromYaw( heading );
		}
		if ( Has( 8 ) )
		{
			if ( Has( 16 ) )
			{
				scanGoal = (scanGoal + 360 * Step / data.ScanRate) % 360;
				pose.z = data.Arc * Wave( scanGoal );
			}
			else
			{
				float turn = Wrap( scanGoal - pose.z );
				if ( MathF.Abs( turn ) < data.Arc ) scanGoal = 360 * Encounter.Roll() - 180;
				pose.z += turn * data.ScanRate * Step;
			}
		}
		if ( data.Period > 0 ) bobPhase = (bobPhase + 360 * Step / data.Period) % 360;
		WorldPosition = (position + Vector3.Up * (Wave( bobPhase ) * data.Bob)) * Unit;
	}

	Vector3 TargetPoint => Target.GetComponent<PlayerController>().IsValid()
		? Target.WorldPosition + Vector3.Up * (4 * Unit) : ImperialTargets.Center( Target );

	void Aim( ref Vector4 pose, Vector3 point )
	{
		var delta = point - WorldPosition;
		bool park = moving && Has( 0x400 );
		float yaw = park ? 0 : Wrap( Bearing( delta ) - heading );
		float pitch = Has( 4 ) ? Math.Clamp( delta.Normal.z, -1, 1 ) : 0;
		pitch = Math.Clamp( MathF.Asin( pitch ) * (180 / MathF.PI), -89.9f, 89.9f );
		pose.x = Wrap( pose.x + Wrap( yaw - pose.x ) * (6 * Step) );
		pose.y += (pitch - pose.y) * (6 * Step);
	}

	// 403724–40399A. Fold before travelling, open before a shot and
	// recover before starting another interval. Endpoints must be crossed.
	bool Fold( ref Vector4 pose, bool close )
	{
		float goal = close ? data.Closed : 0;
		float step = ((data.Closed > 0) == close ? 250 : -250) * Step;
		pose.w += step;
		if ( step > 0 ? pose.w <= goal : pose.w >= goal ) return false;
		pose.w = goal;
		return true;
	}

	void Attack( ref Vector4 pose, Vector3 point )
	{
		if ( moving && Has( 0x800 ) )
		{
			if ( !Has( 0x40 ) || !Fold( ref pose, true ) ) return;
			reload = (1 + Encounter.Roll()) * .5f;
		}
		if ( Has( 0x40 ) )
		{
			if ( reload == -10 )
			{
				if ( !Fold( ref pose, false ) ) return;
				reload = -20;
				Fire( pose, point );
				return;
			}
			if ( reload == -20 )
			{
				if ( Fold( ref pose, true ) ) reload = (1 + Encounter.Roll()) * .5f;
				return;
			}
			if ( (reload -= Step) < 0 ) reload = -10;
			return;
		}
		if ( reload < 0 )
		{
			Fire( pose, point );
			reload = 1 + Encounter.Roll();
		}
		reload -= Step;
	}

	void Fire( Vector4 pose, Vector3 point )
	{
		var aim = WorldRotation * Rotation.FromYaw( pose.x ) * Rotation.FromRoll( pose.y );
		if ( MathF.Abs( aim.Left.z ) > .707f || !Encounter.PatrolRange( point - WorldPosition ) ||
			!EchoPursuit.Clear( this, WorldPosition + Vector3.Up * (1.5f * Unit), Target, point ) ) return;
		Encounter.PatrolSound( 53, WorldPosition, (1 + (2 * Encounter.Roll() - 1) * .1f) * 2.5f, 27000 );
		Bolt( aim, data.Muzzle );
		if ( Has( 0x20 ) ) Bolt( aim, data.Muzzle.WithX( -data.Muzzle.x ) );
	}

	void Bolt( Rotation aim, Vector3 offset )
	{
		var origin = WorldPosition + aim * offset * Unit;
		var spread = Rotation.FromYaw( Encounter.Roll() * 2 - 1 ) * Rotation.FromRoll( Encounter.Roll() * 2 - 1 );
		Encounter.Fire( GameObject, origin, aim * spread.Left, 325, 5, 22.5f, 5, EchoEncounter.ShotKind.Train );
		Shots++;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Encounter.IsValid() || Health <= 0 || !float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;
		int remaining = (int)Math.Max( 0, Health - hit.Damage );
		Encounter.PatrolImpact( hit.Position, WorldPosition, remaining == 0 );
		Health = remaining;
	}

	protected override void BeginPcDeath()
	{
		Sleep();
		if ( (City || Freighter) && Encounter.IsValid() && Encounter.Motion.IsValid() )
			Encounter.Motion.Record( Dfob, new Vector4( 0, 0, 0, Freighter ? -1000 : -1 ), LocalTransform );
		if ( hull.IsValid() ) hull.Enabled = false;
		if ( joints != null ) joints[0].Enabled = false;
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		hum?.Stop();
		hum = null;
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
		hum?.Stop();
		Target = null;
		data = null;
		joints = null;
		scripts = null;
	}
}
