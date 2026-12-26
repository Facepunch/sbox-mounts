using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal readonly record struct Zone( Vector3 Base, float Radius, float Height );
	internal sealed record Walker( Rig Rig, Vector3 Start, float Heading, Vector3 Min, Vector3 Max,
		Zone[] Zones, Vector3[] Entrance, float Ceiling, int Exit, int Trigger, int ObjectIndex );

	internal Walker ReadWalker( Region[] regions, PcMeshes meshes, string name, Action<Model> preview = null, int slot = 0 )
	{
		var groups = ReadGroups();
		var boss = groups.Find( g => g.Type == 0x426f7373 );
		Require( (uint)slot < boss.Count && boss.Stride == 1992 );
		int offset = boss.Offset + slot * boss.Stride;
		int p = objectOrigin + offset;
		float F( int field ) => BitConverter.Int32BitsToSingle( Big( p + field ) );
		Require( Big( p + 116 ) == 0x41545354 && Big( p + 1408 ) == 1 );
		var start = Position( p + 76, true );
		var root = ReadRoot( Big( p + 172 ), start );
		int link = Big( p + 112 );
		var obj = Resolve( groups, link );
		Require( obj.Type == Dfob && Big( objectOrigin + link + 148 ) == offset );
		int pose = ReadRoot( Big( p + 120 ), start ).Node;
		var actor = new Troop( -1, offset, obj.Index, start, root, pose );
		var rig = BuildRig( actor, null, meshes, name );
		preview?.Invoke( rig.Preview( meshes, $"{name}/preview", ReadPose( actor ), true, false ) );
		var zones = new Zone[7];
		for ( int i = 0; i < zones.Length; i++ )
		{
			int refId = Big( p + 1296 + i * 4 );
			Require( Resolve( groups, refId ).Type == 0x45536864 );
			int q = objectOrigin + refId;
			Require( Big( q + 124 ) == offset && F( 1244 + 4 * i ) > 0 );
			float Z( int k ) => BitConverter.Int32BitsToSingle( Big( q + k ) );
			zones[i] = new Zone( Position( q + 112, true ) + Vector3.Up * Z( 100 ), Z( 92 ), Z( 104 ) - Z( 100 ) );
			Require( zones[i].Radius > 0 && zones[i].Height > 0 );
		}
		// Standalone actors have no activation floor, relay, arena or exit.
		if ( regions == null )
			return new Walker( rig, start, F( 16 ), default, default, zones, [], 0, -1, -1, obj.Index );
		var exit = Resolve( groups, Big( objectOrigin + link + 152 ) );
		Require( exit.Type == 0x496e666f );
		var actions = ReadActions();
		var relay = actions.Single( a => a.Binding == obj && a.Opcode == 0x4d737431 );
		if ( slot == 2 )
		{
			Require( relay.Owner == 4 && relay.Slot == 5 && exit.Index == 14 );
			return new Walker( rig, start, F( 16 ), new Vector3( F( 1440 ), F( 1448 ), 0 ),
				new Vector3( F( 1444 ), F( 1452 ), 0 ), zones, [], 0, exit.Index, -1, obj.Index );
		}
		var enter = actions.Single( a => a.Binding == new ObjectId( 0x496e666f, relay.Owner ) && a.Opcode == 0x54726967 );
		var info = groups.Find( g => g.Type == 0x496e666f );
		int source = objectOrigin + info.Offset + enter.Owner * info.Stride;
		Require( Big( source + 100 ) >> 16 == 9 );
		var region = regions[Big( Payload( Big( source + 96 ), 52 ) - 4 )];
		var floor = new List<Vector3>();
		foreach ( int id in GeometryFor( region, 1 ) )
			ReadPolygons( id, (a,b,c,d,n,k) =>
			{
				floor.Add( a.Position ); floor.Add( b.Position ); floor.Add( c.Position );
				if ( n == 4 ) { floor.Add( a.Position ); floor.Add( c.Position ); floor.Add( d.Position ); }
			} );
		return new Walker( rig, start, F( 16 ), new Vector3( F( 1440 ), F( 1448 ), 0 ),
			new Vector3( F( 1444 ), F( 1452 ), 0 ), zones, floor.ToArray(),
			BitConverter.Int32BitsToSingle( region.Value( 5 ) ), exit.Index, enter.Owner, obj.Index );
	}
}
