using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal SkyWorld BuildSkyWorld( int number, PcMeshes meshes, GameObject world, string name, List<Resource> staged, SurfaceLight.Builder light )
	{
		var groups = ReadGroups();
		var ship = groups.Single( g => g.Type == 0x53746674 );
		Require( number is 29 or 30 && ship.Count == 1 && ship.Stride == 596 && meshes.Units == PcMeshes.Scale );
		int p = objectOrigin + ship.Offset;
		var sky = world.AddComponent<SkyWorld>();
		sky.Level = number;
		if ( number == 29 )
		{
			var chase = groups.Single( g => g.Type == 0x43686f72 );
			var field = groups.Single( g => g.Type == 0x41737446 );
			int a = objectOrigin + field.Offset;
			Require( chase.Count == 1 && Big( p + 540 ) == chase.Offset && Big( objectOrigin + chase.Offset + 344 ) != 0 );
			Require( field.Count == 1 && Big( a + 4 ) == 0x1000002 );
			// The eight AstF handles all end at empty group 3.2 in this bank.
			Require( DetailParts( ReadRoot( Big( a + 4 ), default ).Node ).Count == 0 );
			sky.FieldAngle = BitConverter.Int32BitsToSingle( Big( a + 8 ) );
			return sky;
		}

		// Version 6 has one occupied region. Collision (tag 3), ray tests
		// (9) and the rendered world (26) share 2.0. Its second child,
		// the separately posed Destroyer, is owned by the battery builder.
		int room = objectOrigin + Big( objectOrigin + 12 );
		Require( Big( objectOrigin ) == 6 && Big( room - 4 ) == 1 && Big( room + 20 ) == 0x0703091a );
		for ( int i = 1; i <= 3; i++ ) Require( Big( room + 52 + i * 4 ) == 0x2000000 );
		int parent = Pointer( header + 24 );
		Require( NodeInfo( parent ) == (24, 2) );
		var scale = new Basis( Position( parent + 20 ), Position( parent + 32 ), Position( parent + 44 ), Position( parent + 56 ) );
		int station = Pointer( Pointer( parent + 16 ) );
		Require( NodeInfo( station ) == (28, 12) );
		var hull = new PcCollision( this, meshes.Units );
		var collision = new GameObject( true, "Skyhook station" ) { Parent = world };
		collision.Tags.Add( "world" );
		int seen = 0;
		for ( int slot = 0; slot < 12; ++slot )
		{
			int reference = Big( p + 472 + 4 * slot );
			int id = reference & 0xffffff;
			int node = ReadRoot( reference, default ).Node;
			Require( id < 12 && Pointer( Pointer( station + 16 ) + id * 4 ) == node );
			seen |= 1 << id;
			var parts = DetailParts( node ).Select( x => new Part( x.Record, scale.Compose( x.Matrix ) ) ).ToArray();
			light.Add( parts );
			foreach ( var part in parts ) hull.AddPart( part );
			var region = new GameObject( true, $"Station {id}" ) { Parent = world };
			region.AddComponent<ModelRenderer>().Model = meshes.BuildModel( $"{name}/station{id}", parts );
			region.AddComponent<SkyWorldPiece>().Index = slot;
		}
		Require( seen == 4095 );
		var physics = hull.Build( $"{name}/station.vphys" );
		staged.Add( physics );
		var collider = collision.AddComponent<PhysicsCollider>( false );
		collider.Static = true;
		collider.Physics = physics;
		collider.Enabled = true;

		var guns = groups.Single( g => g.Type == 0x50524254 );
		Require( guns.Count == 4 && guns.Stride == 532 );
		Model shared = null;
		for ( int i = 0; i < 4; i++ )
		{
			int q = objectOrigin + guns.Offset + i * guns.Stride;
			int id = Big( q + 236 );
			float F( int offset ) => BitConverter.Int32BitsToSingle( Big( q + offset - 4 ) );
			Require( id == 0x100001e + i && Big( q + 316 ) == 15 && Big( q + 388 ) == 1 );
			Require( F( 0x60 ) == 50 && F( 0x64 ) == 50 && F( 0x68 ) == 0 && F( 0x6c ) == 100 );
			Require( F( 0x184 ) == 0 && F( 0x1a0 ) == 0 );
			var root = ReadRoot( id, default );
			var point = Position( q + 76, true );
			Require( point == root.Translation && NodeInfo( root.Node ) == (20,1) );
			var parts = DetailParts( Pointer( Pointer( root.Node + 16 ) ) );
			Require( parts.Count == 1 && parts[0].Record == 512 && parts[0].Matrix == Basis.Identity );
			shared ??= meshes.BuildModel( $"{name}/turret", parts );
			var obj = new GameObject( true, $"Station PRBT {i}" ) { Parent = world };
			obj.LocalPosition = point * meshes.Units;
			obj.LocalRotation = Rotation.FromYaw( F( 0x14 ) );
			obj.AddComponent<ModelRenderer>().Model = shared;
			var piece = obj.AddComponent<SkyWorldPiece>();
			piece.Index = 12 + i;
			piece.Original = point;
			piece.Heading = F( 0x14 );
		}
		return sky;
	}
}

public sealed class SkyWorldPiece : Component
{
	[Property] public int Index { get; set; }
	[Property] public Vector3 Original { get; set; }
	[Property] public float Heading { get; set; }
	public bool Hidden { get; set; }
	ModelRenderer model;
	protected override void OnUpdate()
	{
		if ( !model.IsValid() ) model = GetComponent<ModelRenderer>();
		if ( model.IsValid() && model.Enabled == Hidden ) model.Enabled = !Hidden;
	}
}
