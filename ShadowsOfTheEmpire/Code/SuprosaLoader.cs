using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal void BuildLoader( GameObject world, EchoEncounter combat, PcMeshes meshes )
	{
		var groups = ReadGroups();
		var group = groups.Find( g => g.Type == 0x426f7373 );
		int p = Payload( group.Offset, 1988 );
		int I( int field ) => Big( p + field - 4 );
		int q = Payload( I( 0x74 ), 160 );
		Require( group.Count == 1 && group.Stride == 1992 && I( 0x78 ) == 0x6c6f6164 &&
			I( 0x584 ) == 1 && I( 0xb0 ) == 0x100003a && Big( q + 148 ) == group.Offset &&
			Resolve( groups, Big( q + 152 ) ).Index == 41 );
		var actor = world.Children.Single( x => x.Name == "City Boss 0 Dfob 0" );
		var body = actor.Children.Single();
		actor.LocalPosition = Position( p + 76, true ) * meshes.Units;
		actor.LocalRotation = body.LocalRotation;
		body.LocalPosition = Vector3.Zero;
		body.LocalRotation = Rotation.Identity;
		actor.Tags.Add( "imperial" );
		actor.Tags.Add( "boss" );
		actor.Tags.Add( "npc" );
		var boss = actor.AddComponent<SuprosaLoader>();
		boss.Body = body;
		boss.Combat = combat;
		boss.Pieces = new GameObject[13];
		boss.Zones = new GameObject[13];
		GameObject Find( GameObject obj, string name )
		{
			if ( obj.Name == name ) return obj;
			foreach ( var child in obj.Children )
				if ( Find( child, name ) is {} found ) return found;
			return null;
		}
		for ( int i = 0; i < 13; i++ )
		{
			int node = ReadRoot( I( 0xd0 + i * 4 ), default ).Node;
			boss.Pieces[i] = Find( body, $"Node {node}" );
			int link = I( 0x514 + i * 4 );
			int s = Payload( link, 128 );
			Require( boss.Pieces[i].IsValid() && Resolve( groups, link ).Type == 0x45536864 &&
				Big( s + 124 ) == group.Offset && I( 0x4e0 + i * 4 ) == 0x42c80000 );
			float F( int field ) => BitConverter.Int32BitsToSingle( Big( s + field ) );
			if ( F( 92 ) <= 0 ) continue;
			var zone = boss.Zones[i] = new GameObject( false, $"Loader EShd {i}" ) { Parent = actor };
			zone.LocalPosition = Position( s + 112, true ) * meshes.Units;
			zone.Tags.Add( "boss" );
			var sink = zone.AddComponent<LoaderZone>();
			sink.OwnerBoss = boss;
			sink.Index = i;
			var hull = zone.AddComponent<HullCollider>( false );
			hull.Type = HullCollider.PrimitiveType.Cylinder;
			hull.Radius = F( 92 ) * meshes.Units;
			hull.Height = (F( 104 ) - F( 100 )) * meshes.Units;
			hull.Center = Vector3.Up * ((F( 104 ) + F( 100 )) * .5f * meshes.Units);
			hull.Enabled = true;
		}
		body.Enabled = false;
	}
}

internal struct LoaderState
{
	internal int State, Hold, Transition, Sequence, Count;
	internal float Hp, Pending, TimeLeft;
	internal bool Weak;
	internal bool Active => State is 0 or 5;
	internal int Side => "0100101101011001010"[Sequence] - '0';
	internal bool Start()
	{
		if ( State != 1 ) return false;
		State = 10;
		Hp = 1000;
		TimeLeft = 6;
		return true;
	}

	internal bool Queue( int zone, float raw )
	{
		if ( !Active || raw <= 0 || !float.IsFinite( raw ) || !(zone is 1 or 2 or 7 || zone == 12 && Weak) ) return false;
		Pending = Math.Max( Pending, raw * .33f * (zone == 12 ? 6 : .5f) );
		return true;
	}

	internal void Flush()
	{
		if ( Pending == 0 ) return;
		Hp -= Math.Min( Pending, 15 );
		Pending = 0;
		if ( Hp >= 1 ) return;
		Hp = 0;
		State = 11;
		TimeLeft = 5;
	}

	internal void Advance( float dt )
	{
		TimeLeft -= dt;
		if ( State == 10 && TimeLeft <= 0 ) Change( 0 );
		else if ( State == 11 && TimeLeft is > 0 and < 1 ) State = 4;
	}

	void Change( int state )
	{
		State = state;
		if ( Transition == 0 ) Transition = 15;
		if ( state == 5 ) Hold = 60;
	}

	internal void Decide( Vector3 point, float facing, float distance )
	{
		if ( State == 0 )
		{
			if ( point.x is >= 99 and <= 148 && point.y is >= -48 and <= 1 ) return;
			if ( facing >= .5f && distance <= 20 ) Change( 5 );
		}
		else if ( State == 5 && --Hold <= 0 && Count == 0 && (facing < .5f || distance > 20) ) Change( 0 );
	}

	internal float Reach => Count < 16 ? 6.25f + 3.1f * (Count - 10) : 24.85f - 3.1f * (Count - 16);
	internal bool Extend( float angle, ref int joint, ref float delta )
	{
		if ( State != 5 || Transition != 0 ) return false;
		switch ( Count )
		{
			case 0: joint = 0; delta = .2f; break;
			case 8: joint = 0; delta = -.8f; break;
			case 10: joint = 1; delta = -3.1f; break;
			case 12: joint = 2; delta = -3.1f; break;
			case 14: joint = 3; delta = -3.1f; break;
			case 16: joint = 3; delta = 3.1f; break;
			case 18: joint = 2; delta = 3.1f; break;
			case 20: joint = 1; delta = 3.1f; break;
		}
		if ( ++Count > 22 )
		{
			Sequence = (Sequence + 1) % 19;
			Count = 0;
			return false;
		}
		float a = angle * MathF.PI / 180;
		if ( angle > 0 && Count is >= 10 and < 16 && Reach * MathF.Sin( a ) > 12 - 3.2f * MathF.Cos( a ) )
		{
			Count = 32 - Count;
			delta = -delta;
		}
		return Reach * MathF.Cos( a ) > 0;
	}
}

public sealed class LoaderZone : Component, Component.IDamageable
{
	[Property] public SuprosaLoader OwnerBoss { get; set; }
	[Property] public int Index { get; set; }
	public float Health => OwnerBoss.IsValid() ? OwnerBoss.DisplayHealth : 0;
	public float MaxHealth => 1000;
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( OwnerBoss.IsValid() ) OwnerBoss.Shot( Index, hit );
	}
}

public sealed class SuprosaLoader : MountedNpc, Component.IDamageable
{
	const float Unit = PcMeshes.Scale, Dt = .02f;
	[Property] public EchoEncounter Combat { get; set; }
	[Property] public GameObject Body { get; set; }
	[Property] public GameObject[] Pieces { get; set; }
	[Property] public GameObject[] Zones { get; set; }
	LoaderState ai = new() { State = 1 };
	public float DisplayHealth => ai.Hp;
	public int State => ai.State;
	NpcClock clock;
	Component target;
	float poll, lift, delta;
	int joint;
	Vector3 aim = Vector3.Left;
	Vector2 angles;
	Vector4 first, second;
	bool revealed;
	internal override bool CombatReady => ai.Active && Combat.IsValid() && EchoEncounter.Living( Combat.CombatPlayer );
	protected override void OnStart() { }

	internal void Activate()
	{
		if ( !Networking.IsHost || !Combat.IsValid() || !ai.Start() ) return;
		MaxHealth = 1000;
		HitPoints = ai.Hp;
		RegisterActor( 5 * Unit );
		Present();
		Publish();
	}

	void IDamageable.OnDamage( in DamageInfo hit ) => Shot( -1, hit );
	internal void Shot( int zone, in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Combat.IsValid() || hit.Attacker == GameObject || !ai.Queue( zone, hit.Damage ) ) return;
		Combat.HitEffect( hit );
		BossHud.Hit( this, hit );
	}
	protected override void OnDeath( IDamageable.DeathEvent death ) { }

	// No client simulation. The four samples belong to Dfob 0 in this
	// map instance. Negative keys cannot collide with authored Dfobs.
	void Publish()
	{
		var m = Combat.Motion;
		if ( !m.IsValid() ) return;
		m.Record( -1, first );
		m.Record( -2, second );
		m.Record( -3, new Vector4( angles.x, angles.y, lift, ai.Weak ? 1 : 0 ) );
		m.Record( 0, new Vector4( ai.State, ai.Hp, ai.Count, ai.Sequence ), LocalTransform );
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !Combat.IsValid() ) return;
		if ( !Networking.IsHost )
		{
			var m = Combat.Motion;
			if ( !m.IsValid() || !m.Read( 0, out var state, GameObject ) ||
				!m.Read( -1, out first ) || !m.Read( -2, out second ) || !m.Read( -3, out var pose ) ) return;
			ai.State = (int)state.x;
			ai.Hp = state.y;
			angles = new( pose.x, pose.y );
			lift = pose.z;
			ai.Weak = pose.w != 0;
			Present();
			return;
		}
		if ( ai.State is 1 or 4 ) return;
		base.OnUpdate();
		for ( int n = clock.Steps( Time.Delta ); n > 0 && ai.State != 4; --n ) Step();
		Present();
		Publish();
	}

	void Present()
	{
		bool show = ai.State is not (1 or 4);
		if ( show != revealed )
		{
			revealed = Body.Enabled = show;
			if ( show ) GetComponentInParent<CityMusic>()?.Boss();
			foreach ( var zone in Zones )
				if ( zone.IsValid() ) zone.Enabled = show;
		}
		if ( !show ) return;
		Zones[12].Enabled = ai.Weak;
		if ( lift != 0 ) Pieces[0].LocalPosition = Pieces[0].LocalPosition.WithZ( lift * Unit );
		Arm( 2, first, angles.x );
		Arm( 7, second, angles.y );
	}

	void Arm( int index, Vector4 offsets, float angle )
	{
		Pieces[index].LocalRotation = Rotation.FromRoll( angle );
		if ( offsets == default ) return;
		for ( int j = 0; j < 4; ++j )
		{
			var segment = Pieces[index + 1 + j];
			segment.LocalPosition = segment.LocalPosition.WithY( Unit * (j switch { 0 => offsets.x, 1 => offsets.y, 2 => offsets.z, _ => offsets.w }) );
		}
	}

	void Step()
	{
		if ( ai.State is 10 or 11 )
		{
			ai.Advance( Dt );
			if ( ai.State == 4 )
			{
				HitPoints = 0;
				GetComponentInParent<SuprosaMission>()?.LoaderKilled();
			}
			return;
		}
		ai.Flush();
		if ( ai.State == 11 ) { target = null; return; }
		if ( HitPoints != ai.Hp ) HitPoints = ai.Hp;
		if ( !CombatReady ) { target = null; return; }
		if ( !target.IsValid() || !ImperialTargets.Hostile( target, this ) ) target = null;
		if ( (poll -= Dt) <= 0 )
		{
			poll = .2f;
			target = ImperialTargets.Nearest( this, WorldPosition + Vector3.Up * (5 * Unit), default, -1, float.MaxValue, true );
		}
		if ( !target.IsValid() && !ImperialTargets.IgnorePlayers ) target = Combat.CombatPlayer;
		if ( !target.IsValid() ) return;
		var p = LocalPosition / Unit;
		var point = GameObject.Parent.WorldTransform.PointToLocal( target.WorldPosition ) / Unit;
		var diff = point - p;
		float distance = diff.Length;
		float facing = Vector3.Dot( LocalRotation.Left, diff.Normal );
		if ( ai.State == 0 && ai.Transition == 0 && facing >= .5f && distance > 6 )
			p += diff.Normal * (16 * Dt);
		p = new Vector3( Math.Clamp( p.x, 99, 148 ), Math.Clamp( p.y, -48, 1 ), 3.485f );
		LocalPosition = p * Unit;
		ai.Decide( point, facing, distance );
		if ( ai.State == 5 && lift != 6.5f ) ai.Weak = true;
		if ( ai.State == 0 && lift == 6.5f ) ai.Weak = false;
		if ( ai.Transition > 0 )
		{
			lift = 6.5f + .06f * (ai.State == 5 ? 15 - ai.Transition : ai.Transition);
			ai.Transition--;
		}
		Track( GameObject.Parent.WorldTransform.PointToLocal( ImperialTargets.Center( target ) ) / Unit - p );
		if ( distance < 8 ) Combat.Impact( GameObject, target.GameObject, WorldPosition, WorldPosition, .5f );
	}

	void Track( Vector3 to )
	{
		int side = ai.Side;
		float x = side == 0 ? -5.3f : 5.3f;
		var desired = (to - LocalRotation * new Vector3( x, 0, 5 )).Normal;
		var right = new Vector3( aim.y, -aim.x, 0 ).Normal;
		var up = Vector3.Cross( right, aim ).Normal;
		aim = (aim + (right * Vector3.Dot( right, desired ) + up * (desired.z - aim.z)) * (2 * Dt)).Normal;
		LocalRotation = Rotation.FromYaw( MathF.Atan2( -aim.x, aim.y ) * (180 / MathF.PI) );
		float goal = -MathF.Asin( Math.Clamp( aim.z, -1, 1 ) ) * (180 / MathF.PI);
		static float Approach( float a, float b )
		{
			if ( a > b ) a -= 3;
			if ( a < b ) a += 3;
			return MathF.Abs( a - b ) < 1 ? b : a;
		}
		angles = new( Approach( angles.x, side == 0 ? goal : 0 ), Approach( angles.y, side == 1 ? goal : 0 ) );
		if ( ai.State != 5 || ai.Transition != 0 ) return;
		ref var arm = ref (side == 0 ? ref first : ref second);
		if ( ai.Count == 0 ) arm = new Vector4( -1.5f, -1.5f, -1.5f, -1.5f );
		if ( ai.Count == 10 ) NpcFx.SoundAt( this, 27, WorldPosition, side == 0 ? .25f : .3f, 32000 );
		float angle = side == 0 ? angles.x : angles.y;
		bool fire = ai.Extend( angle, ref joint, ref delta );
		if ( ai.Count == 0 ) return;
		arm += new Vector4( joint == 0 ? delta : 0, joint <= 1 ? delta : 0, joint <= 2 ? delta : 0, delta );
		if ( !fire ) return;
		var rotation = WorldRotation * Rotation.FromRoll( angle );
		var origin = WorldPosition + WorldRotation * new Vector3( side == 0 ? -3.5f : 3.5f, 4, 2.5f ) * Unit - rotation.Left * (3.2f * Unit);
		for ( int j = 0; j < 4; ++j )
		{
			var offset = (j < 2 ? rotation.Forward : rotation.Up) * ((j % 2 == 0 ? .5f : -.5f) * Unit);
			Combat.Fire( GameObject, origin + offset, rotation.Left, 0, 2, ai.Reach - 2, .01f, EchoEncounter.ShotKind.Train );
		}
	}
}
