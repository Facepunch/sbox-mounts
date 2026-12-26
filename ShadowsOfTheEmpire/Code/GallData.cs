using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record GallActor( int ObjectIndex, int Death, Vector3 Start, float Heading,
		Vector3 Min, Vector3 Max, Rig Rig, Model Model, Zone[] Zones, Model[] Pieces );

	internal GallActor ReadGallActor( PcPictures pictures, PcMeshes meshes, string name, bool ship, bool preview )
	{
		var groups = ReadGroups();
		var boss = groups.Find( x => x.Type == 0x426f7373 );
		Require( boss.Count == 3 && boss.Stride == 1992 );
		int offset = boss.Offset + (ship ? boss.Stride : 0);
		int p = objectOrigin + offset;
		float F( int j ) => BitConverter.Int32BitsToSingle( Big( p + j ) );
		Require( Big( p + 116 ) == (ship ? 0x736c6176 : 0x626f6261) && Big( p + 1408 ) == 1 );
		int link = Big( p + 112 );
		var obj = Resolve( groups, link );
		var death = Resolve( groups, Big( objectOrigin + link + 152 ) );
		Require( obj.Type == Dfob && Big( objectOrigin + link + 148 ) == offset &&
			death.Type == 0x496e666f && death.Index == (ship ? 42 : 41) );
		var start = Position( p + 76, true );
		var root = ReadRoot( Big( p + 172 ), start );
		Rig rig = null;
		Model model = null;
		Model[] pieces = null;
		var zones = new Zone[ship ? 12 : 1];
		if ( ship )
		{
			int assembly = Pointer( Pointer( root.Node + 16 ) );
			Require( NodeInfo( assembly ) == (24, 13) );
			if ( preview ) model = meshes.BuildModel( name, DetailParts( assembly ) );
			pieces = new Model[11];
			pieces[7] = meshes.BuildModel( $"{name}/body", DetailParts( Pointer( Pointer( assembly + 16 ) ) ) );
			for ( int i = 0; i < 7; ++i )
			{
				int node = ReadRoot( Big( p + 204 + i*4 ), default ).Node;
				Require( NodeInfo( node ) == (20, 1) );
				pieces[i] = meshes.BuildModel( $"{name}/piece{i}", DetailParts( Pointer( Pointer( node + 16 ) ) ) );
			}
			for ( int i = 0; i < 3; ++i )
			{
				int engine = ReadRoot( Big( p + 204 + (i+4)*4 ), default ).Node;
				Require( Position( engine + 56 ) == Vector3.Right );
				int effect = ReadRoot( Big( p + 204 + (i+7)*4 ), default ).Node;
				var parts = DetailParts( Pointer( Pointer( effect + 16 ) ) );
				Require( parts.Count == 1 && parts[0].Record == 1431+i &&
					Picture( parts[0].Record ) == (i == 2 ? 891 : 892) );
				pieces[8+i] = meshes.BuildEffect( $"{name}/exhaust{i}", parts );
			}
			for ( int i = 0; i < zones.Length; ++i )
			{
				int id = Big( p + 1296 + 4*i );
				int q = objectOrigin + id;
				Require( Resolve( groups, id ).Type == 0x45536864 && Big( q + 124 ) == offset && F(1244 + 4*i) == 100 );
				float Z( int j ) => BitConverter.Int32BitsToSingle( Big( q + j ) );
				zones[i] = new Zone( Position( q + 112, true ) + Vector3.Up * Z(100), Z(92), Z(104) - Z(100) );
			}
		}
		else
		{
			var actor = new Troop( -4, offset, obj.Index, start, root, ReadRoot( Big( p + 120 ), start ).Node );
			rig = BuildSkeleton( actor, meshes, name, -4, 1 );
			ReadHunterClips( actor, rig, pictures );
			Require( rig.Clips.Count == 12 );
			if ( preview ) model = rig.Preview( meshes, name + "/preview", ReadPose( actor ), false, false );
			zones[0] = new Zone( Vector3.Up * F(100), F(92), F(104) - F(100) );
		}
		return new( obj.Index, death.Index, start, BitConverter.Int32BitsToSingle( Big( objectOrigin + link + 116 ) ), new( F(1440), F(1448), F(1456) ),
			new( F(1444), F(1452), F(1460) ), rig, model, zones, pieces );
	}
}
