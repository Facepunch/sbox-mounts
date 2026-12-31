using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal Model[][] BuildCargo( GameObject world, PcMeshes meshes, string name )
	{
		var groups = ReadGroups();
		var g = groups.Find( x => x.Type == 0x426f7878 );
		Require( g.Count == 52 && g.Stride == 224 );
		var frames = new Model[g.Count][];
		for ( int i = 0; i < g.Count; i++ )
		{
			int offset = g.Offset + i * g.Stride;
			int p = objectOrigin + offset;
			int I( int field ) => Big( p + field );
			float F( int field ) => BitConverter.Int32BitsToSingle( I( field ) );
			var binding = Resolve( groups, I( 108 ) );
			int q = Payload( I( 108 ), 160 );
			var at = Position( p + 4, true );
			Require( binding.Type == Dfob && Big( q + 148 ) == offset && Big( q + 152 ) == 0 &&
				Big( q + 128 ) == I( 212 ) && I( 132 ) == 0 && I( 140 ) == 8 && Position( p + 112, true ) == Vector3.Zero );
			int Child( int node, int index ) => Pointer( Pointer( node + 16 ) + index * 4 );
			int root = ReadRoot( I( 212 ), at ).Node;
			int selector = Child( root, 0 );
			float scale = 1;
			if ( NodeInfo( selector ).Table == 24 )
			{
				scale = Position( selector + 20 ).x;
				Require( scale == 2 && Position( selector + 32 ).y == scale && Position( selector + 44 ).z == scale );
				selector = Child( selector, 0 );
			}
			Require( F( 124 ) == scale * 1.5f && I( 216 ) >> 24 == 4 &&
				selector == Pointer( header + 32 ) + (I( 216 ) & 0xffffff) * 24 &&
				NodeInfo( selector ) == (32, 5) && NodeInfo( Child( selector, 4 ) ).Count == 0 );
			var models = frames[i] = new Model[4];
			for ( int j = 0; j < 4; j++ )
				models[j] = meshes.BuildModel( $"{name}/cargo{i}_{j}", DetailParts( Child( selector, j ) ) );
			var obj = new GameObject( true, $"Cargo {i}" ) { Parent = world };
			obj.LocalPosition = at * meshes.Units;
			obj.LocalRotation = Rotation.FromYaw( F( 16 ) );
			obj.LocalScale = Vector3.One * scale;
			obj.AddComponent<ModelRenderer>().Model = models[0];
			obj.AddComponent<BoxCollider>().Scale = Vector3.One * (3 * meshes.Units);
			var box = obj.AddComponent<SuprosaCargo>();
			box.Index = i;
			box.Dfob = binding.Index;
			box.Radius = F( 124 );
			box.Heading = F( 16 );
		}
		return frames;
	}
}

public sealed class SuprosaCargo : Component, Component.IDamageable
{
	[Property] public int Index { get; set; }
	[Property] public int Dfob { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Heading { get; set; }
	public int Damage { get; private set; }
	public float Health => Damage > 20 ? 0 : 21 - Damage;
	public float MaxHealth => 21;
	internal int Region;
	internal bool Falling;
	float velocity;
	internal SuprosaMission Mission;
	internal static int Hit( int value, float amount ) => value > 20 || amount <= 0 || !float.IsFinite( amount )
		? value : value + (amount > 59 ? 10 : 2);
	internal static int Frame( int value ) => value > 20 ? 4 : Math.Min( 3, value / 5 );

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Mission.IsValid() ||
			hit.Attacker.IsValid() && hit.Attacker.GetComponentInParent<SuprosaCargo>().IsValid() ) return;
		int next = Hit( Damage, hit.Damage );
		if ( next == Damage ) return;
		Show( next );
		Mission.CargoHit( this, hit.Position );
	}

	internal void Show( int value )
	{
		if ( value == Damage ) return;
		int old = Frame( Damage );
		Damage = value;
		int frame = Frame( value );
		if ( frame == old ) return;
		var renderer = GetComponent<ModelRenderer>();
		if ( frame < 4 ) renderer.Model = FootLevel.For( 22 ).Cargo[Index][frame];
		else
		{
			Falling = false;
			renderer.Enabled = false;
			GetComponent<BoxCollider>().Enabled = false;
		}
	}

	// 40F3D0 uses horizontal squared distance and requires the supporting
	// top to be below the current centre. 40F1C7 adds .05 of clearance.
	internal void Fall( SuprosaCargo[] all, float floor, float dt )
	{
		var p = LocalPosition / PcMeshes.Scale;
		foreach ( var other in all )
		{
			if ( other == this || other.Region != Region || other.Health <= 0 ) continue;
			var q = other.LocalPosition / PcMeshes.Scale;
			float top = q.z + other.Radius;
			if ( top <= floor || top >= p.z ) continue;
			float r = Radius + other.Radius;
			if ( (q - p).WithZ( 0 ).LengthSquared < r * r * (Heading == other.Heading ? 1 : 2) ) floor = top;
		}
		float goal = floor + Radius + .05f;
		velocity -= dt;
		if ( p.z + velocity > goal ) p.z += velocity;
		else
		{
			Falling = p.z > goal;
			if ( !Falling ) velocity = 0;
			p.z = goal;
		}
		LocalPosition = p * PcMeshes.Scale;
	}
}
