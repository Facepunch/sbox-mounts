using System;
using Sandbox;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record RaceData( RaceTile[] Tiles, RaceToken[] Tokens, RaceClip Dock );
	internal sealed record RaceTile( Basis Matrix, int[] Links, SewerTriangle[] Faces, int[] Tokens )
	{
		internal Vector3 Local( Vector3 point )
		{
			var d = point - Matrix.Origin;
			return new( d.Dot( Matrix.X ), d.Dot( Matrix.Y ), d.Dot( Matrix.Z ) );
		}
	}
	internal readonly record struct RaceToken( int Index, bool Life, Vector3 Point, float Heading );
	internal sealed record RaceClip( Vector3[] Positions, Vector3[] Orientations, float[] Port, float[] Starboard, float Rate );

	internal RaceData BuildRaceWorld( GameObject world, PcMeshes meshes, List<Resource> staged, Action<int, Basis> lightTile = null )
	{
		const string path = "sote/race17";
		var groups = ReadGroups();
		var items = groups.Single( g => g.Type == Dfob );
		Require( items.Count == 13 && items.Stride == 164 && meshes.Units == PcMeshes.SwoopScale && Big( objectOrigin ) == 6 );
		var tokens = new RaceToken[items.Count];
		var models = new Dictionary<int,Model>();
		for ( int i = 0; i < tokens.Length; ++i )
		{
			int q = objectOrigin + items.Offset + i * items.Stride;
			int kind = Big( q + 132 );
			Require( kind == (i == 0 ? 4 : 21) && Big( q + 100 ) == 0x1ffff && Big( q + 136 ) == 0x3f800000 );
			var point = Position( q + 104, true );
			var root = ReadRoot( Big( q + 128 ), point );
			Require( NodeInfo( root.Node ) == (20,1) && (root.Translation - point).Length < .0001f );
			int shared = Pointer( Pointer( root.Node + 16 ) );
			if ( !models.TryGetValue( shared, out var model ) )
				models.Add( shared, model = meshes.BuildModel( $"{path}/pickup{kind}_{i}", DetailParts( shared ) ) );
			float yaw = BitConverter.Int32BitsToSingle( Big( q + 116 ) );
			tokens[i] = new( i, kind == 4, point, yaw );
			var obj = new GameObject( true, $"Race pickup {i}" ) { Parent = world };
			obj.LocalPosition = point * meshes.Units;
			obj.LocalRotation = Rotation.FromYaw( yaw );
			obj.AddComponent<ModelRenderer>().Model = model;
			obj.AddComponent<RaceWorldPiece>().Index = i + 97;
		}
		Require( models.Count == 3 );

		// Version 6 is a linked list, descending from 96. All transforms
		// in this bank are exact right-angle bases at the region center.
		var tiles = new RaceTile[97];
		var sources = new Dictionary<int,(Model Model, PhysicsGroupDescription Physics, SewerTriangle[] Faces)>();
		int a = Big( objectOrigin + 12 ), covered = 0;
		for ( int i = 96; i >= 0; --i )
		{
			int p = Payload( a, 184 );
			Require( Big( p - 4 ) == i && Big( p + 20 ) == 0x0103091a && Big( p + 24 ) is 0x07000000 or 0x07170000 );
			int shape = Big( p + 52 ), reference = Big( p + 60 );
			Require( shape == Big( p + 56 ) && reference == Big( p + 64 ) && shape >> 24 == 5 && reference == 0x2000000 + i );
			int node = Pointer( header + 24 ) + i * 72;
			var matrix = new Basis( Position( node + 20 ), Position( node + 32 ), Position( node + 44 ), Position( node + 56 ) );
			Require( matrix.Origin == Position( p, true ) && NodeInfo( node ) == (24,1) );
			int shared = Pointer( Pointer( node + 16 ) );
			Require( shared == Pointer( header + 36 ) + 24 * (shape & 0xffffff) );
			if ( !sources.TryGetValue( shared, out var tile ) )
			{
				var parts = DetailParts( shared );
				var physics = new PcCollision( this, meshes.Units );
				var faces = new List<SewerTriangle>();
				foreach ( var part in parts )
				{
					physics.AddPart( part );
					ContactTriangles( part, faces );
				}
				var name = $"{path}/tile{shape & 0xffffff}";
				tile = (meshes.BuildModel( name, parts ), physics.Build( name + ".vphys" ), faces.ToArray());
				sources.Add( shared, tile );
				staged.Add( tile.Physics );
			}
			lightTile?.Invoke( shared, matrix );
			var obj = new GameObject( true, $"Race sector {i}" ) { Parent = world };
			obj.LocalPosition = matrix.Origin * meshes.Units;
			obj.LocalRotation = Rotation.LookAt( matrix.X, matrix.Z );
			obj.Tags.Add( "world" );
			obj.AddComponent<ModelRenderer>().Model = tile.Model;
			obj.Tags.Add( "sote_course" );
			var collider = obj.AddComponent<PhysicsCollider>( false );
			collider.Static = true;
			collider.Physics = tile.Physics;
			collider.Enabled = true;
			var links = new List<int>();
			int first = Big( p + 68 );
			Require( Big( Payload( first, 4 ) - 4 ) == a );
			for ( int j = Payload( first, 4 ); Big( j ) != 0; j += 4 )
			{
				int neighbor = Big( Payload( Big( j ), 4 ) - 4 );
				Require( (uint)neighbor < tiles.Length && links.Count < tiles.Length );
				links.Add( neighbor );
			}
			var chain = new List<int>();
			int item = Big( p + 24 ) == 0x07170000 ? Big( p + 72 ) : 0;
			while ( item != 0 )
			{
				int index = (item - items.Offset) / items.Stride;
				Require( (uint)index < items.Count && item == items.Offset + items.Stride * index &&
					Big( objectOrigin + item + 92 ) == a && (covered & (1 << index)) == 0 );
				covered |= 1 << index;
				chain.Add( index );
				item = Big( objectOrigin + item + 156 );
			}
			tiles[i] = new( matrix, links.ToArray(), tile.Faces, chain.ToArray() );
			a = Big( p + 180 );
		}
		Require( a == 0 && covered == 8191 );
		var doly = groups.Single( g => g.Type == 0x446f6c79 );
		var sky = ReadRoot( Big( objectOrigin + doly.Offset + 152 ), default );
		Require( sky.Node == Pointer( header + 20 ) );
		var backdrop = new GameObject( true, "Race backdrop" ) { Parent = world };
		backdrop.AddComponent<ModelRenderer>().Model = meshes.BuildModel( path + "/sky", DetailParts( Pointer( Pointer( sky.Node + 16 ) ) ) );
		backdrop.AddComponent<RaceWorldPiece>().Index = 110;
		var clip = RaceDock( world, meshes, path );
		world.AddComponent<RaceWorld>();
		return new( tiles, tokens, clip );
	}
}
