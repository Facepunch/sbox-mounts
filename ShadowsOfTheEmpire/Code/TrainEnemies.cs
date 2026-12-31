using Sandbox;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record TrainGun( int Slot, int Health, bool Heavy, Model Model, float Radius, Vector3 Center, Rotation Base,
		int Trigger, int Node, float Fraction, int Stop, int Leader, TrainRoute.State Path, Vector3 Offset,
		Vector3 Follow, Vector3 Vertical, Vector3 Lateral, float Min, float Max );
	internal sealed record Rider( int Slot, int Car, Vector3 Local, float Yaw, Rig Rig, float Range );
	internal sealed record TrainRoster( TrainGun[] Guns, Rider[] Riders );

	internal TrainRoster ReadRoster( Stream exe, PcMeshes meshes, TrainRoute route )
	{
		var groups = ReadGroups();
		var guns = groups.Single( x => x.Type == 0x5447756e );
		var guards = groups.Single( x => x.Type == 0x54547270 );
		var cars = groups.Single( x => x.Type == 0x54726169 );
		Require( guns.Count == 31 && guns.Stride == 412 && guards.Count == 13 && guards.Stride == 288 );
		using var r = new BinaryReader( exe, System.Text.Encoding.UTF8, true );
		int Int() => r.ReadInt32();
		static float Finite( float value )
		{
			Require( float.IsFinite( value ) );
			return value;
		}
		float Float() => Finite( r.ReadSingle() );
		float Scalar( int offset ) => Finite( BitConverter.Int32BitsToSingle( Big( offset ) ) );
		Vector3 V() => new( Float(), Float(), Float() );
		var models = new Dictionary<int,Model>();
		var battery = new List<TrainGun>();
		// Steam file addresses of the four RSet tables used by 40A605.
		for ( int i = 0; i < guns.Count; i++ )
		{
			exe.Position = 0xc8598 + 12 * i;
			if ( Int() is 0 or -1 or -2 ) continue;
			int hp = Int(), flag = Int();
			Require( hp > 0 && hp <= int.MaxValue / 3 && flag is 0 or 1 );
			int health = hp * 3 / 2;
			bool moving = flag != 0;
			exe.Position = 0xc8710 + 24 * i;
			var center = V();
			var rotation = Rig.Rotate( V() );
			exe.Position = 0xc89f8 + 12 * i;
			int trigger = Int(), node = Int();
			float fraction = Float();
			exe.Position = 0xc8b70 + 28 * i;
			var path = new TrainRoute.State { A = Int(), B = Int(), C = Int(), D = Int(), T = Float(), Speed = Float(), Length = Float() };
			int p = objectOrigin + guns.Offset + i * guns.Stride;
			float radius = Scalar( p + 96 ), min = Scalar( p + 164 ), max = Scalar( p + 168 );
			Vector3 Vec( int field ) => Position( p + field, true );
			long relative = (long)Big( p + 216 ) - cars.Offset - 96;
			Require( !moving || (relative >= 0 && relative < (long)cars.Count * cars.Stride && relative % cars.Stride == 0) );
			int leader = moving ? (int)(relative / cars.Stride) : -1;
			Require( node is >= 0 and < 143 && fraction is >= 0 and <= 1 &&
				(uint)path.A < 143 && (uint)path.B < 143 && (uint)path.C < 143 && (uint)path.D < 143 &&
				path.T is >= 0 and <= 1 && path.Speed is >= -1 and <= 1 && path.Length == -1 );
			Require( trigger >= 0 && trigger < cars.Count && Big( p + 220 ) == cars.Offset + cars.Stride * trigger + 96 &&
				Big( p + 224 ) == node && moving == ((Big( p + 148 ) & 0x100) != 0) );
			int root = ReadRoot( Big( p + 400 ), default ).Node;
			int head = Pointer( Pointer( root + 16 ) );
			int scale = Pointer( Pointer( head + 16 ) );
			Require( head == ReadRoot( Big( p + 404 ), default ).Node && NodeInfo( scale ) == (24,1) &&
				Position( scale + 20 ).x == .125f && Position( scale + 32 ).y == .125f && Position( scale + 44 ).z == .125f );
			if ( !models.TryGetValue( scale, out var model ) )
			{
				var records = ModelGeometry( new( scale, default, default ) );
				models[scale] = model = meshes.BuildModel( $"sote/train/gun{models.Count}",
					records.Select( id => new Part( id, Basis.Identity ) ) );
			}
			battery.Add( new( i, health, (Big( p + 148 ) & 3) == 1, model, radius, center, rotation, trigger, node, fraction,
				Big( p + 228 ), leader, path, Vec(192), Vec(204), Vec(236), Vec(248), min, max ) );
		}

		var rigs = new Dictionary<int,Rig>();
		var riders = new List<Rider>();
		for ( int i = 0; i < guards.Count; i++ )
		{
			exe.Position = 0x338878 + 8 * i;
			if ( Int() is 0 or -1 or -2 ) continue;
			int car = Int();
			exe.Position = 0x338740 + 24 * i;
			var local = V();
			float yaw = Float();
			int offset = guards.Offset + guards.Stride * i;
			int p = objectOrigin + offset;
			int kind = Big( p + 108 ) & 15;
			Require( kind is 2 or 3 && car >= 0 && car < 23 );
			if ( !rigs.TryGetValue( kind, out var rig ) )
			{
				var start = Position( p + 76, true );
				var root = ReadRoot( Big( p + 280 ), start );
				var troop = new Troop( i, offset, -1, start, root, ReadRoot( Big( p + 164 ), start ).Node );
				int parent = Pointer( Pointer( root.Node + 16 ) );
				float scale = Position( parent + 20 ).x;
				Require( scale == .05f && Pointer( Pointer( parent + 16 ) ) == troop.PoseNode );
				var motions = ReadMotions( troop ).ToArray();
				float factor = Scalar( objectOrigin + motions[0].Offset + 8 );
				rigs[kind] = rig = DecodeRig( troop, null, meshes, $"sote/train/rider{kind}",
					kind == 2 ? 4 : -3, motions, factor, scale * 10 );
			}
			local.z = Deck( route.Cars[car].Model, local );
			riders.Add( new( i, car, local, yaw, rig, Scalar( p + 136 ) ) );
		}
		Require( battery.Count == 26 && riders.Count == 12 && rigs.Count == 2 && models.Count == 2 );
		return new( battery.ToArray(), riders.ToArray() );
	}

	// RSet drops each slot onto its own car. Intersect the very same
	// triangles used by the deck collider, once in car-local units.
	float Deck( int model, Vector3 local )
	{
		float floor = float.NegativeInfinity;
		void Triangle( Vector3 a, Vector3 b, Vector3 c )
		{
			var u = b-a;
			var v = c-a;
			var p = local*10-a;
			float det = u.x*v.y-u.y*v.x;
			if ( MathF.Abs( det ) < .000001f ) return;
			float s = (p.x*v.y-p.y*v.x)/det;
			float t = (u.x*p.y-u.y*p.x)/det;
			if ( s < 0 || t < 0 || s+t > 1 ) return;
			float z = (a.z + u.z*s + v.z*t) * .1f;
			if ( z <= local.z ) floor = Math.Max( floor, z );
		}
		foreach ( int index in TrainGeometry( 36, model ) )
			ReadFaces( index, f => {
				Triangle( f.A, f.B, f.C );
				if ( f.Corners == 4 ) Triangle( f.A, f.C, f.D );
			} );
		Require( float.IsFinite( floor ) );
		return floor;
	}
}

public sealed partial class EchoEncounter
{
	internal void ClearTrainShots( TrainRun run )
	{
		for ( int i = 0; i < pool.Length; ++i )
		{
			ref var shot = ref pool[i];
			if ( shot.Kind != ShotKind.Train || shot.Life <= 0 ) continue;
			// Map unload can destroy the enemy before the run. Keep live
			// shots belonging to other trains, discard orphaned train shots.
			if ( shot.Owner.IsValid() && shot.Owner.GetComponentInParent<TrainRun>() != run ) continue;
			shot.Life = 0;
			shot.Owner = null;
			if ( shot.Visual.IsValid() ) shot.Visual.Enabled = false;
		}
	}

	internal void TrainExplosion( Vector3 point, Vector3 normal, float size )
	{
		Play( Cue.Explosion, point );
		FlashAt( point, normal, size );
	}
}

public sealed class TrainEnemy : Component, Component.IDamageable
{
	const float Units = PcMeshes.Scale * 10;
	TrainRun run;
	internal int RosterIndex { get; set; }
	EchoEncounter combat;
	LevelData.TrainGun gun;
	LevelData.Rider rider;
	TrainRoute.State path;
	GameObject[] joints;
	Collider shape;
	bool waiting, braking, awake, heard;
	int burst;
	float sleep, cooldown, vertical, lateral, yaw, pitch, timer, frame;
	enum Mode { Idle, Turn, Attack, Hurt, Die, Dead, Frozen }
	Mode state;
	bool Droid => rider?.Rig.Kind == 4;
	public float Health { get; private set; }
	public float MaxHealth => gun?.Health ?? 100;

	internal void Init( TrainRun owner, EchoEncounter encounter, LevelData.TrainGun battery, LevelData.Rider guard )
	{
		run = owner;
		combat = encounter;
		gun = battery;
		rider = guard;
		if ( gun != null )
		{
			var visual = new GameObject( true, "TGun head" ) { Parent = GameObject };
			visual.LocalScale = Vector3.One * 1.25f;
			visual.AddComponent<ModelRenderer>().Model = gun.Model;
			shape = GameObject.AddComponent<SphereCollider>( false );
			((SphereCollider)shape).Radius = gun.Radius * Units;
			vertical = gun.Vertical.z;
			lateral = gun.Lateral.z;
		}
		else
		{
			joints = rider.Rig.Attach( GameObject, true );
			var hull = GameObject.AddComponent<HullCollider>( false );
			hull.Radius = (Droid ? .5f : .25f) * Units;
			hull.Height = (Droid ? 1.2f : .6f) * Units;
			hull.Center = Vector3.Up * (hull.Height * .5f);
			shape = hull;
		}
		if ( Networking.IsHost ) ResetPosition();
		else GameObject.Enabled = false;
	}

	// Frozen riders retain the last evaluated clip, not the Idle clip.
	LevelData.Move poseClip;
	float poseSample;
	internal readonly record struct Snapshot( Transform Root, float Health, float Sample, byte Clip, byte ModeId, bool Visible, bool Solid )
	{
		// NetDictionary supports engine vectors, not mount-defined values.
		// Preserve both floats exactly. Mode and two flags fit into ten bits.
		internal Vector4 Encode() => new( Health, Sample, Clip, ModeId | (Visible ? 256 : 0) | (Solid ? 512 : 0) );
		internal static Snapshot Decode( Transform root, Vector4 value )
		{
			int bits = (int)value.w;
			return new( root, value.x, value.y, (byte)value.z, (byte)(bits & 255), (bits & 256) != 0, (bits & 512) != 0 );
		}
	}

	internal Snapshot Capture() => new( WorldTransform, Health, poseSample, (byte)poseClip, (byte)state, GameObject.Enabled, shape.Enabled );

	internal void Restore( Snapshot pose, bool reset )
	{
		if ( Networking.IsHost ) return;
		if ( !reset && pose == Capture() ) return;
		bool snap = reset || !GameObject.Enabled;
		if ( snap && shape.Enabled ) shape.Enabled = false;
		Health = pose.Health;
		state = (Mode)pose.ModeId;
		WorldTransform = pose.Root;
		if ( rider != null ) ApplyPose( (LevelData.Move)pose.Clip, pose.Sample );
		shape.Enabled = pose.Solid;
		GameObject.Enabled = pose.Visible;
		if ( snap ) Transform.ClearInterpolation();
	}

	internal void ResetPosition()
	{
		// 48EC41 retains terminal state 6. 40A685 revives destroyed guns.
		if ( state == Mode.Dead && rider != null ) return;
		Health = MaxHealth;
		state = Mode.Idle;
		frame = yaw = pitch = cooldown = 0;
		heard = false;
		burst = 0;
		timer = .5f;
		shape.Enabled = true;
		if ( gun != null )
		{
			path = gun.Path;
			waiting = true;
			if ( gun.Leader >= 0 ) run.Route.Advance( ref path, 0, 0 );
			else path.Position = gun.Center;
			braking = gun.Stop >= 0 && run.Route.Live[gun.Trigger].A >= gun.Stop;
			PlaceGun( 0 );
			sleep = 0;
		}
		else
		{
			PlaceRider();
			Pose();
		}
		awake = run.AwakeAt( WorldPosition / Units );
		GameObject.Enabled = awake;
		Transform.ClearInterpolation();
	}

	static float Oscillate( Vector3 wave, ref float phase, float dt )
	{
		if ( wave.y == 0 ) return 0;
		phase = (phase + dt * 360 / wave.y) % 360;
		return wave.x * MathF.Sin( phase * MathF.PI / 180 );
	}

	void PlaceGun( float dt )
	{
		var basis = gun.Leader >= 0 ? TrainRun.TransformFor( path ).Rotation : gun.Base;
		var position = path.Position + basis * gun.Offset;
		if ( dt > 0 )
			position += Vector3.Up * Oscillate( gun.Vertical, ref vertical, dt ) +
				gun.Base.Forward * Oscillate( gun.Lateral, ref lateral, dt );
		WorldPosition = position * Units;
		WorldRotation = gun.Base * LevelData.Rig.Rotate( new Vector3( yaw, pitch, 0 ) );
	}

	static float Wrap( float a ) => a - 360 * MathF.Floor( (a + 180) / 360 );

	void GunStep( PlayerController player, float dt )
	{
		if ( (sleep -= dt) <= 0 )
		{
			sleep = 1;
			awake = run.AwakeAt( WorldPosition / Units );
			GameObject.Enabled = awake;
		}
		if ( !awake ) return;
		ref var trigger = ref run.Route.Live[gun.Trigger];
		if ( waiting ) waiting = trigger.A < gun.Node || trigger.T < gun.Fraction;
		else if ( gun.Leader >= 0 )
		{
			run.Route.Advance( ref path, dt, 0 );
			if ( braking )
			{
				float speed = MathF.Abs( path.Speed );
				path.Speed *= speed <= .002f ? 0 : speed <= .1f ? .99f : .9f;
			}
			else
			{
				braking = gun.Stop >= 0 && trigger.A >= gun.Stop;
				var delta = ImperialTargets.IgnorePlayers ? Vector3.Zero : player.WorldPosition / Units - path.Position +
					player.WorldRotation * Rotation.FromYaw( -90 ) * gun.Follow;
				path.Speed = run.Route.Live[gun.Leader].Speed + Vector3.Dot( delta, path.Forward ) / 300;
			}
		}
		PlaceGun( dt );
		if ( ImperialTargets.IgnorePlayers ) return;
		var target = player.WorldPosition + Vector3.Up * (.4f * Units);
		var dir = gun.Base.Inverse * (target - WorldPosition);
		float rate = (gun.Heavy ? 25 : 4) * .5f * dt;
		yaw += Wrap( dir.EulerAngles.yaw - 90 - yaw ) * rate;
		pitch += (Math.Clamp( -dir.EulerAngles.pitch, -89.9f, 89.9f ) - pitch) * rate;
		if ( !waiting && cooldown < 0 )
		{
			float Spread() => (2 * combat.Roll() - 1) * (gun.Heavy ? .1f : 4);
			yaw += Spread();
			pitch += Spread();
		}
		WorldRotation = gun.Base * LevelData.Rig.Rotate( new Vector3( yaw, pitch, 0 ) );
		if ( waiting ) return;
		if ( cooldown < 0 )
		{
			if ( Clear( player, WorldPosition, target ) )
				Shoot( WorldPosition, WorldRotation.Left, 1600, 10, 40 );
			cooldown = gun.Min + (gun.Max - gun.Min) * combat.Roll();
		}
		cooldown -= dt;
	}

	bool Clear( PlayerController player, Vector3 from, Vector3 target )
	{
		var trace = Scene.Trace.Ray( from, target ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return !trace.Hit || trace.GameObject.GetComponentInParent<PlayerController>() == player;
	}

	void Shoot( Vector3 start, Vector3 direction, float speed, float damage, float length )
	{
		if ( run.Motion is {} motion ) OrdMotion.Bolt( motion.Id, RosterIndex, start, direction, speed, length );
		ShowShot( start, direction, speed, damage, length );
	}

	internal void ShowShot( Vector3 start, Vector3 direction, float speed, float damage, float length )
	{
		combat.Play( EchoEncounter.Cue.Shot, start );
		combat.Fire( GameObject, start, direction, speed * 10, damage, length * 10, .5f, EchoEncounter.ShotKind.Train );
	}

	void PlaceRider()
	{
		var car = run.Cars[rider.Car];
		WorldPosition = car.WorldPosition + car.WorldRotation * (rider.Local * Units);
		WorldRotation = car.WorldRotation * Rotation.FromYaw( rider.Yaw + yaw );
	}

	void Pose()
	{
		var rig = rider.Rig;
		var move = state switch
		{
			Mode.Attack => LevelData.Move.Attack,
			Mode.Die => LevelData.Move.Die,
			Mode.Hurt when !Droid => LevelData.Move.Hurt,
			_ => LevelData.Move.Idle
		};
		var clip = rig.Clips[move];
		float sample = Math.Clamp( (frame - 1) / (state == Mode.Attack && !Droid ? 3 : 1), 0, clip[0].Length - 1 );
		ApplyPose( move, sample );
	}

	void ApplyPose( LevelData.Move move, float sample )
	{
		poseClip = move;
		poseSample = sample;
		var rig = rider.Rig;
		var clip = rig.Clips[move];
		joints[0].LocalPosition = LevelData.Rig.Blend( rig.Heights[move], sample );
		for ( int i = 0; i < joints.Length; i++ )
		{
			joints[i].LocalRotation = LevelData.Rig.Rotate( LevelData.Rig.BlendAngles( clip[i], sample ) );
			if ( i > 0 && rig.Translations != null )
			{
				var offsets = rig.Translations[move][i];
				joints[i].LocalPosition = LevelData.Rig.Blend( offsets, offsets.Length == 1 ? 0 : sample );
			}
		}
	}

	void Attack( PlayerController player, bool second )
	{
		var muzzle = Droid ? new Vector3( second ? -.4f : .4f, .366f, .95f ) : new Vector3( -.02f, .1f, .41f );
		var start = WorldPosition + WorldRotation * (muzzle * Units);
		var target = player.WorldPosition + Vector3.Up * (player.CurrentHeight * .5f);
		if ( !Clear( player, start, target ) )
		{
			Turn();
			return;
		}
		var aim = (target - start).EulerAngles;
		aim.yaw += combat.Roll() * 2 - 1;
		aim.pitch += combat.Roll() * 2 - 1;
		var direction = aim.ToRotation().Forward;
		if ( Droid ) Shoot( start, direction, 120, 20, 15 );
		else
		{
			// Type 3 has zero lifetime. Only the initial .6-unit sweep runs.
			var hit = Scene.Trace.Ray( start, start + direction * (.6f * Units) ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( hit.Hit ) combat.Impact( GameObject, hit.GameObject, start, hit.EndPosition, 50 );
		}
	}

	void Turn()
	{
		state = Mode.Turn;
		timer = 1 + combat.Roll();
		frame = 0;
	}

	internal void Step( PlayerController player, float dt )
	{
		if ( state == Mode.Dead ) return;
		if ( gun != null ) { GunStep( player, dt ); return; }
		PlaceRider();
		awake = run.AwakeAt( WorldPosition / Units );
		if ( GameObject.Enabled != awake ) GameObject.Enabled = awake;
		if ( !awake ) return;
		if ( ImperialTargets.IgnorePlayers && state != Mode.Die )
		{
			heard = false;
			burst = 0;
			if ( state is Mode.Turn or Mode.Attack || (state is Mode.Hurt or Mode.Frozen && (timer -= dt) <= 0) )
			{
				state = Mode.Idle;
				timer = .5f;
				frame = 0;
			}
			if ( state == Mode.Idle ) frame = (frame + dt * (Droid ? 10 : 20)) % (Droid ? 80 : 82);
			Pose();
			return;
		}
		var delta = (player.WorldPosition - WorldPosition) / Units;
		float previous = frame;
		timer -= dt;
		switch ( state )
		{
			case Mode.Frozen:
				if ( timer > 0 ) return;
				state = Mode.Idle;
				timer = .5f;
				frame = 0;
				break;
			case Mode.Die:
				if ( timer <= 0 )
				{
					state = Mode.Dead;
					GameObject.Enabled = false;
					return;
				}
				frame += dt * (Droid ? 10 : 9);
				break;
			case Mode.Hurt:
				if ( timer <= 0 ) Turn();
				break;
			case Mode.Idle:
				float noise = Math.Max( .8f, player.Body.Velocity.Length / (Units * 200) * 50 );
				heard |= delta.LengthSquared < noise * noise;
				frame = (frame + dt * (Droid ? 10 : 20)) % (Droid ? 80 : 82);
				if ( timer <= 0 )
				{
					if ( heard ) Turn();
					else timer = .5f;
				}
				break;
			default:
				var flat = delta.WithZ( 0 ).Normal;
				yaw += Math.Clamp( Wrap( flat.EulerAngles.yaw - WorldRotation.Left.EulerAngles.yaw ), -40, 40 );
				PlaceRider();
				if ( state == Mode.Turn )
				{
					frame = (frame + dt * (Droid ? 10 : 20)) % (Droid ? 80 : 82);
					if ( timer <= 0 && delta.LengthSquared < rider.Range && Vector3.Dot( WorldRotation.Left, flat ) > .98f )
					{
						state = Mode.Attack;
						frame = Droid ? 20 : 1;
					}
				}
				else if ( Droid )
				{
					frame += dt * 15;
					if ( frame > 41 ) frame -= 40;
					// 48DBD6 uses bits 16..19 as a three-update burst counter.
					burst = frame >= 10 || burst == 2 ? 0 : burst + 1;
					if ( burst != 0 ) Attack( player, burst == 2 );
				}
				else
				{
					frame += dt * 30;
					if ( previous < 35 && frame >= 35 ) Attack( player, false );
					if ( frame > 91 )
					{
						frame -= 90;
						NpcFx.SoundAt( run.Motion, 39, WorldPosition, 1, 25000 );
					}
				}
				break;
		}
		Pose();
	}

	internal bool Freeze()
	{
		if ( !Networking.IsHost || rider == null || Health <= 0 ) return false;
		state = Mode.Frozen;
		timer = 10;
		return true;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Health <= 0 || hit.Attacker == GameObject || !float.IsFinite( hit.Damage ) || hit.Damage <= 0 ) return;
		if ( gun != null && hit.Attacker.IsValid() && hit.Attacker.GetComponent<TrainEnemy>().IsValid() ) return;
		if ( rider != null ) NpcFx.SoundAt( run.Motion, 32, WorldPosition, 1, 30000 );
		Health = Math.Max( 0, Health - hit.Damage );
		if ( gun != null ) Health = (int)Health;
		if ( Health > 0 )
		{
			if ( rider == null ) return;
			if ( state != Mode.Hurt ) timer = .4f;
			burst = 0;
			state = Mode.Hurt;
			frame = 0;
			return;
		}
		shape.Enabled = false;
		if ( gun != null || Droid )
		{
			var normal = (combat.Player.IsValid() ? combat.Player.WorldPosition - WorldPosition : Vector3.Up).Normal;
			float size = 20 * (gun?.Radius ?? .5f) + combat.Roll() * .5f;
			combat.TrainExplosion( WorldPosition, normal, size );
			if ( run.Motion is {} motion ) OrdMotion.Flash( motion.Id, WorldPosition, normal, size );
		}
		if ( gun != null )
		{
			state = Mode.Dead;
			GameObject.Enabled = false;
			return;
		}
		if ( !Droid ) NpcFx.SoundAt( run.Motion, 38, WorldPosition, 1, 25000 );
		state = Mode.Die;
		timer = 3;
		frame = 0;
	}

	protected override void OnDestroy()
	{
		run = null;
		combat = null;
		joints = null;
		shape = null;
		rider = null;
		gun = null;
	}
}
