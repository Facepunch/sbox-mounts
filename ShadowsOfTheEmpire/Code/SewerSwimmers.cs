using Sandbox;
using System;
using System.Linq;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// All four link chains bind the same 28 channel descriptors. The level
	// owns one sample bank. Scene instances keep only their own joint links.
	internal sealed class SwimData
	{
		internal readonly Vector3[][] Angles = new Vector3[28][];
	}

	SwimData BuildSewerSwimmers( SewerCreatures assembly, PcMeshes meshes, string name )
	{
		var world = assembly.GameObject;
		var groups = ReadGroups();
		var blasts = groups.Find( g => g.Type == 0x426c7374 );
		Require( blasts.Count == 72 && blasts.Stride == 184 );
		Model Shape( int slot, int group, string label )
		{
			int r = objectOrigin + blasts.Offset + blasts.Stride * slot;
			Require( (Big( r + 92 ) & 65535) == group );
			var root = ReadRoot( Big( r + 140 ), default );
			var parts = ModelGeometry( root ).OrderBy( id => id ).Select( id => new Part( id, Basis.Identity ) ).ToArray();
			if ( group == 3 )
			{
				Require( parts.Length == 1 && Picture( parts[0].Record ) == 633 );
				return meshes.BuildEffect( $"{name}/{label}", parts );
			}
			Require( parts.Length == 2 && Picture( parts[0].Record ) == 274 && Picture( parts[1].Record ) == 275 );
			return meshes.BuildModel( $"{name}/{label}", parts );
		}
		var strand = Shape( 40, 4, "tether" );
		foreach ( var part in assembly.Parts )
		{
			var cord = part.GameObject.AddComponent<SewerCord>();
			cord.Segments = new GameObject[6];
			for ( int j = 0; j < 6; ++j )
			{
				var piece = new GameObject( true, $"Tether {j}" ) { Parent = part.GameObject };
				piece.AddComponent<ModelRenderer>().Model = strand;
				cord.Segments[j] = piece;
			}
			cord.Pose( part );
		}
		var shot = Shape( 38, 3, "swimshot" );
		var school = world.AddComponent<SewerSchool>();
		school.Assembly = assembly;
		school.Bolts = new GameObject[2];
		for ( int i = 0; i < 2; ++i )
		{
			var bolt = new GameObject( false, $"Blst {38 + i}" ) { Parent = world };
			bolt.AddComponent<ModelRenderer>().Model = shot;
			school.Bolts[i] = bolt;
		}
		school.Actors = new SewerSwimmer[4];
		var data = new SwimData();
		var descriptors = new int[28];
		var troop = groups.Find( g => g.Type == 0x54726f70 );
		for ( int slot = 12; slot <= 15; ++slot )
		{
			int offset = troop.Offset + troop.Stride * slot;
			int p = objectOrigin + offset;
			var obj = Resolve( groups, Big( p + 108 ) );
			Require( obj.Type == Dfob && obj.Index == slot + 23 && Big( p + 112 ) == (slot == 15 ? 17 : 1) );
			var actor = world.Children.Single( c => c.Name == $"City Trop {slot} Dfob {obj.Index}" );
			var byName = new Dictionary<string, GameObject>();
			void Index( GameObject parent )
			{
				foreach ( var child in parent.Children )
				{
					if ( child.Name.StartsWith( "Node " ) ) byName.Add( child.Name, child );
					Index( child );
				}
			}
			Index( actor );
			int node = ReadRoot( Big( p + 280 ), default ).Node;
			var root = byName[$"Node {node}"];
			actor.LocalPosition = Position( p + 76, true ) * PcMeshes.Scale;
			root.LocalPosition -= actor.LocalPosition;
			actor.LocalRotation = root.LocalRotation;
			root.LocalRotation = Rotation.Identity;
			actor.Tags.Add( "npc" );
			actor.Tags.Add( "sewer_creature" );
			var ai = actor.AddComponent<SewerSwimmer>();
			school.Actors[slot - 12] = ai;
			ai.School = school;
			ai.Slot = slot;
			ai.Joints = new GameObject[28];
			ai.InitialWait = BitConverter.Int32BitsToSingle( Big( p + 124 ) );
			var clip = Chains( slot, offset, 196 ).Single();
			Require( clip.Tag == 0x64695472 && clip.Frames == 30 );
			ai.InitialFrame = BitConverter.Int32BitsToSingle( Big( objectOrigin + clip.Offset ) );
			ai.InitialElapsed = BitConverter.Int32BitsToSingle( Big( p + 208 ) );
			int first = Big( p + 164 ) & 0xffffff;
			foreach ( var track in ReadTracks( clip ) )
			{
				int joint = track.Node - first;
				Require( (uint)joint < 28 );
				ai.Joints[joint] = byName[$"Node {Pointer( header + 20 ) + 72 * track.Node}"];
				if ( slot != 12 ) { Require( descriptors[joint] == track.Offset ); continue; }
				descriptors[joint] = track.Offset;
				var keys = data.Angles[joint] = new Vector3[30];
				for ( int j = 0; j < keys.Length; ++j ) keys[j] = Keys( clip, track, j );
			}
			Require( ai.Joints.All( j => j != null ) );
			var hull = actor.AddComponent<BoxCollider>();
			hull.Scale = new Vector3( 5.6f, 5.6f, 6 ) * PcMeshes.Scale;
		}
		return data;
	}
}

public sealed class SewerCord : Component
{
	[Property] public GameObject[] Segments { get; set; }
	readonly Vector3[] points = new Vector3[7];
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		var part = GetComponent<SewerPart>();
		if ( part.IsValid() && part.Registered && ((IDamageable)part).Health > 0 ) Pose( part );
	}
	internal void Pose( SewerPart part )
	{
		var (p, end, control) = part.Tether();
		SewerMotion.Knots( points, p, end, control );
		for ( int i = 0; i < 6; i++ )
		{
			var segment = Segments[i];
			if ( !segment.IsValid() ) continue;
			var d = points[i+1] - points[i];
			segment.LocalPosition = part.LocalRotation.Inverse * ((points[i] - p) * PcMeshes.Scale);
			segment.LocalRotation = part.LocalRotation.Inverse * Rotation.LookAt( d ) * Rotation.FromYaw( -90 );
			segment.LocalScale = new Vector3( .1f, d.Length, .1f );
		}
	}
}

public sealed class SewerSchool : Component
{
	[Property] public SewerCreatures Assembly { get; set; }
	[Property] public SewerSwimmer[] Actors { get; set; }
	[Property] public GameObject[] Bolts { get; set; }
	internal float AttackRate = 15;
	internal EchoEncounter Encounter => Assembly.Encounter;
	struct Shot
	{
		internal GameObject Shooter;
		internal Vector3 Tip, Direction;
		internal float Remaining, Length;
		internal bool Initial, Contracting;
	}
	readonly Shot[] shots = new Shot[2];
	int cursor;

	internal void Launch( GameObject owner, Vector3 point, Vector3 direction )
	{
		// 401022 and 40121A cycle the group cursor even if a slot is live.
		int index = cursor;
		cursor = (cursor + 1) % shots.Length;
		shots[index] = new Shot { Shooter = owner, Tip = point, Direction = direction,
			Remaining = 1.2f, Initial = true, Length = 9 };
		Bolts[index].WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( -90 );
	}

	void Travel( int i, float dt )
	{
		ref var s = ref shots[i];
		var bolt = Bolts[i];
		// 401089 reads speed before length in the 75F944 row.
		float step = s.Initial ? 9 : 2 * dt;
		if ( !s.Initial ) s.Remaining -= dt;
		else s.Initial = false;
		if ( s.Contracting ) s.Length -= step * 2;
		if ( s.Remaining < 0 || s.Length < 0 )
		{
			s = default;
			bolt.Enabled = false;
			return;
		}
		if ( !s.Contracting )
		{
			var end = s.Tip + s.Direction * (step * PcMeshes.Scale);
			var ray = Scene.Trace.Ray( s.Tip, end ).UseHitboxes();
			if ( s.Shooter.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( s.Shooter );
			var trace = ray.Run();
			if ( trace.Hit )
			{
				var owner = s.Shooter;
				s.Shooter = null;
				s.Length += (trace.EndPosition - s.Tip).Length / PcMeshes.Scale - step;
				s.Contracting = true;
				Encounter.Impact( owner, trace.GameObject, s.Tip, trace.EndPosition, 30 );
				s.Tip = trace.EndPosition;
			}
			else s.Tip = end;
		}
		bolt.WorldPosition = s.Tip - s.Direction * (s.Length * PcMeshes.Scale);
		bolt.LocalScale = new Vector3( .1f, s.Length, .1f );
		bolt.Enabled = s.Length > 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || !Assembly.IsValid() || !Encounter.IsValid() ) return;
		foreach ( var actor in Actors )
			if ( actor.IsValid() && actor.Active ) actor.ThinkPc( Time.Delta );
		foreach ( var actor in Actors )
			if ( actor.IsValid() && actor.Active ) actor.MovePc( Time.Delta );
		for ( int i = 0; i < shots.Length; i++ )
			if ( shots[i].Length > 0 ) Travel( i, Time.Delta );
	}

	protected override void OnDisabled()
	{
		for ( int i = 0; i < shots.Length; i++ )
		{
			shots[i] = default;
			if ( Bolts != null && Bolts[i].IsValid() ) Bolts[i].Enabled = false;
		}
	}
}

internal struct SwimAnimation
{
	internal float Frame, Elapsed, Previous;
	internal int Row;
	internal float Rate;
	bool second;

	internal void Request( int row, float attackRate, bool force )
	{
		if ( Row == row && !force ) { Elapsed = 0; return; }
		float limit = Row switch { 1 => .6f, 2 => .4f, 4 => 10, _ => 0 };
		int Priority( int i ) => i == 4 ? 10 : i == 5 ? 5 : 0;
		if ( Elapsed < limit && Priority( Row ) >= Priority( row ) ) return;
		Row = row;
		Elapsed = 0;
		Rate = row switch { 1 => 12, 2 => attackRate, 4 => 10, 5 => 40, _ => 2 };
	}

	internal int Marker()
	{
		int side = second ? 1 : Previous > Frame ? 0 : -1;
		second = side == 0;
		Previous = Frame;
		return side;
	}

	internal void Advance( int state, bool close, float dt, float attackRate )
	{
		if ( state == 2 ) Request( 1, attackRate, false );
		double sum = (double)Elapsed + dt;
		Elapsed = (float)sum;
		if ( Row == 2 && sum > 1 ) Request( 1, attackRate, true );
		if ( state == 8 || !close && state is 1 or 3 ) return;
		Frame += Rate * dt;
		while ( Frame > 30 ) Frame -= 29;
	}
}

public sealed class SewerSwimmer : MountedNpc, Component.IDamageable
{
	const float Unit = PcMeshes.Scale;
	[Property] public SewerSchool School { get; set; }
	[Property] public int Slot { get; set; }
	[Property] public GameObject[] Joints { get; set; }
	[Property] public float InitialWait { get; set; }
	[Property] public float InitialFrame { get; set; }
	[Property] public float InitialElapsed { get; set; }
	SwimAnimation animation;
	Component target;
	float timer;
	float floorOffset = -850;
	int region = -1;
	int state;
	bool Close => Slot == 15;
	Vector3 Facing => WorldRotation * Vector3.Right;
	EchoEncounter Encounter => School.Encounter;
	internal override bool CombatReady => target.IsValid() && state != 0 && state != 5 && School.IsValid() && School.Active &&
		Encounter.IsValid() && EchoEncounter.Living( Encounter.CombatPlayer );

	protected override void OnStart()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		animation = new SwimAnimation { Rate = 2, Frame = InitialFrame, Elapsed = InitialElapsed };
		timer = InitialWait;
		MaxHealth = 60;
		RegisterActor( 3 * Unit );
		HitPoints = 60;
	}

	void Enter( int next )
	{
		state = next;
		switch ( state )
		{
			case 0: target = null; timer = 1.5f; animation.Request( 0, School.AttackRate, true ); break;
			case 1: timer = 1.5f + Encounter.Roll(); animation.Request( 3, School.AttackRate, true ); break;
			case 2: timer = 1 + Encounter.Roll(); break;
			case 3:
				animation.Request( 2, School.AttackRate, true );
				timer = 1 + Encounter.Roll();
				School.AttackRate = 15 + 10 * Encounter.Roll();
				School.Assembly.Attack( WorldPosition, false );
				break;
			case 4:
				timer = 1;
				School.Assembly.Attack( WorldPosition, true );
				animation.Request( 5, School.AttackRate, true );
				break;
			case 8: timer = 10; break;
		}
	}

	internal bool Freeze()
	{
		if ( !Networking.IsHost || state is 4 or 5 || HitPoints <= 0 ) return false;
		bool first = state != 8;
		Enter( 8 );
		return first;
	}

	internal void ThinkPc( float dt )
	{
		if ( state == 5 ) return;
		timer -= dt;
		var player = Encounter.CombatPlayer;
		if ( state is 4 or 8 )
		{
			if ( timer <= 0 ) Enter( target.IsValid() && EchoEncounter.Living( player ) ? 1 : 0 );
			return;
		}
		if ( state == 0 )
		{
			if ( timer > 0 ) return;
			if ( ImperialTargets.IgnorePlayers || !EchoEncounter.Living( player ) || (player.WorldPosition - WorldPosition).LengthSquared > 1800 * Unit * Unit )
			{
				Enter( 0 );
				return;
			}
			target = player;
			Enter( Close ? 2 : 1 );
			return;
		}
		if ( !EchoEncounter.Living( player ) ) { Enter( 0 ); return; }
		var other = ImperialTargets.Nearest( this, WorldPosition, Facing, -1,
			ImperialTargets.IgnorePlayers ? float.MaxValue : (player.WorldPosition - WorldPosition).LengthSquared, true );
		if ( ImperialTargets.IgnorePlayers && !other.IsValid() ) { Enter( 0 ); return; }
		target = other.IsValid() && other.GameObject != player.GameObject ? other : player;
		var flat = (target.WorldPosition - WorldPosition).WithZ( 0 );
		float alignment = Facing.Dot( flat.Normal );
		float distance = flat.LengthSquared / (Unit * Unit);
		if ( state == 3 )
		{
			animation.Request( 2, School.AttackRate, true );
			int side = animation.Marker();
			if ( side >= 0 ) Strike( side );
			if ( timer <= 0 )
			{
				if ( distance > 144 ) Enter( 2 );
				else timer = .1f + .5f * Encounter.Roll();
			}
			return;
		}
		if ( timer > 0 || alignment <= .98f ) return;
		if ( (state == 1 || distance < 144) && Encounter.PatrolRange( flat ) ) Enter( 3 );
		else if ( state == 2 && (distance > 900 || !Close) ) Enter( 1 );
	}

	void Strike( int side )
	{
		var origin = WorldPosition + Vector3.Up * ((side == 0 ? -1 : 3) * Unit);
		var center = ImperialTargets.Center( target );
		var aim = (center - origin - Facing * (2.2f * Unit)).EulerAngles;
		int spread = 1 + Slot % 4;
		float yaw = aim.yaw + (2 * Encounter.Roll() - 1) * spread;
		float pitch = aim.pitch - (2 * Encounter.Roll() - 1) * spread;
		if ( MathF.Abs( pitch ) > 45 || !EchoPursuit.Clear( this, origin, target, center ) )
		{
			Enter( 2 );
			// Class 1 clears both randomized strafe flags on the next think.
			if ( Encounter.Roll() < .75f ) Encounter.Roll();
			return;
		}
		School.Launch( GameObject, origin + Facing * (2.2f * Unit), Rotation.From( pitch, yaw, 0 ).Forward );
	}

	internal void MovePc( float dt )
	{
		if ( state == 5 ) return;
		float previousFrame = animation.Frame;
		animation.Advance( state, Close, dt, School.AttackRate );
		var bank = FootLevel.Swimmers;
		if ( bank != null && previousFrame != animation.Frame )
			for ( int i = 0; i < Joints.Length; i++ )
				Joints[i].LocalRotation = LevelData.Rig.Rotate( LevelData.Rig.BlendAngles( bank.Angles[i], animation.Frame - 1 ) );
		if ( !CombatReady || state is 4 or 8 ) return;
		var delta = target.WorldPosition - WorldPosition;
		var flat = delta.WithZ( 0 );
		if ( !Encounter.PatrolRange( flat ) ) return;
		if ( state == 2 )
		{
			var half = new Vector3( 2.8f, 2.8f, 3 ) * Unit;
			if ( !EchoPursuit.Advance( this, new BBox( -half, half ), Facing * (8 * Unit * dt) ) ) timer = 0;
		}
		var floor = Scene.Trace.Ray( WorldPosition, WorldPosition.WithZ( -200 * Unit ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "trigger" ).Run();
		if ( floor.Hit && !floor.StartedSolid )
		{
			float z = WorldPosition.z;
			float height = floor.EndPosition.z;
			// 49E6CB/49E72C pass the moving floor transform separately
			// from the resolved height. 4A2555 follows only a downward delta.
			var surface = floor.GameObject.GetComponent<SewerSurface>();
			int next = surface.IsValid() ? surface.Region : -1;
			float offset = next >= 0 ? surface.LocalPosition.z / Unit : -850;
			if ( next == region && offset > -850 && floorOffset > offset )
				z -= (floorOffset - offset) * Unit;
			region = next;
			floorOffset = offset;
			if ( z - height > .02f * Unit )
			{
				z += Math.Clamp( delta.z / Unit + 4, -3, 3 ) * Unit * dt;
				z = MathF.Min( z, -16 * Unit );
			}
			else if ( z < height ) z = MathF.Min( height, z + 40 * dt * Unit );
			WorldPosition = WorldPosition.WithZ( MathF.Max( z, height ) );
		}
		EchoPursuit.Turn( this, Facing, flat, true, dt );
	}

	float IDamageable.Health { get => HitPoints; set => HitPoints = value; }
	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( !Networking.IsHost || Scene.IsEditor || !School.IsValid() || state == 5 ||
			!float.IsFinite( info.Damage ) || info.Damage <= 0 ) return;
		var ray = Scene.Trace.Ray( WorldPosition + Vector3.Up * (3 * Unit), info.Position )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
		if ( ray.StartedSolid || ray.Hit && ray.Fraction < 1 ) return;
		bool player = info.Attacker.IsValid() && info.Attacker.GetComponentInParent<PlayerController>().IsValid();
		if ( !info.Attacker.IsValid() || info.Attacker.GetComponentInParent<EchoCombat>() is not { Beast: true } )
			School.Assembly.Impact( WorldPosition );
		HitPoints = MathF.Max( 0, HitPoints - info.Damage );
		if ( HitPoints <= 0 ) return;
		if ( player && !ImperialTargets.IgnorePlayers && EchoEncounter.Living( Encounter.CombatPlayer ) ) target = Encounter.CombatPlayer;
		if ( state != 0 || player ) Enter( 4 );
	}

	protected override void BeginPcDeath()
	{
		if ( state == 5 ) return;
		state = 5;
		target = null;
		School.Assembly.Voice( WorldPosition, true );
		GetComponent<BoxCollider>( true ).Enabled = false;
		foreach ( var renderer in GameObject.GetComponentsInChildren<ModelRenderer>( true ) ) renderer.Enabled = false;
	}
	protected override void OnDeath( IDamageable.DeathEvent death ) { }
	protected override void OnDisabled()
	{
		target = null;
		region = -1;
		floorOffset = -850;
		base.OnDisabled();
	}
}
