using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record Patrol( int Kind, int Flags, int Health, Vector3 Start, float Heading,
		float Radius, float Bottom, float Top, float Delay, float Pause, float Travel, float Speed,
		float Arrival, Vector3[] Path, float Closed, float Ratio, Vector3 Muzzle, float ScanRate,
		float Arc, float Bob, float Period, float Wake, float Sleep, Rig Model );

	internal Patrol[] GallPatrols( PcMeshes meshes, string name )
	{
		var groups = ReadGroups();
		var group = groups.Find( g => g.Type == 0x50617472 );
		Require( group.Stride == 368 && group.Count is 20 or 14 );
		var list = new Patrol[group.Count];
		// Each Dfob has its own transform and selector. Within one Gall section
		// each of the five kinds references the same local geometry and pivots.
		var models = new Rig[6];
		for ( int i = 0; i < list.Length; i++ )
		{
			int offset = group.Offset + group.Stride * i;
			int p = objectOrigin + offset;
			int I( int field ) => Big( p + field );
			float F( int field ) => BitConverter.Int32BitsToSingle( I( field ) );
			Vector3 V( int field ) => Position( p + field, true );
			int obj = I( 108 ), kind = I( 116 ), flags = I( 112 );
			Require( Resolve( groups, obj ).Type == Dfob && Big( objectOrigin + obj + 148 ) == offset &&
				Big( objectOrigin + obj + 128 ) == I( 340 ) && Big( objectOrigin + obj + 152 ) == 0 &&
				Resolve( groups, I( 328 ) ).Type == 0x48756d6e && V( 4 ) == V( 76 ) &&
				kind is >= 1 and <= 5 && flags is 0x100c or 0x1dd8 or 0x1de0 && I( 120 ) == 1 &&
				I( 124 ) > 0 && F( 96 ) > 0 && F( 104 ) > F( 100 ) && F( 236 ) > 0 );
			models[kind] ??= PatrolRig( p, meshes, $"{name}/patr{kind}" );
			list[i] = new( kind, flags, I( 124 ), V( 4 ), F( 16 ), F( 96 ), F( 100 ), F( 104 ),
				F( 128 ), F( 132 ), F( 136 ), F( 160 ), F( 164 ), [V( 168 ), V( 180 ), V( 192 )],
				F( 208 ), F( 212 ), V( 216 ), F( 236 ), F( 240 ), F( 244 ), F( 248 ), F( 256 ), F( 260 ), models[kind] );
		}
		return list;
	}

	Rig PatrolRig( int p, PcMeshes meshes, string name )
	{
		// 403CA6–403D63. Slot zero is the actor transform. The first
		// selector branch is live, the second is the empty destroyed pose.
		int Child( int node, int i ) => Pointer( Pointer( node + 16 ) + 4 * i );
		int root = ReadRoot( Big( p + 340 ), default ).Node;
		int selector = Child( root, 0 );
		Require( NodeInfo( selector ) == (32, 2) && NodeInfo( Child( selector, 1 ) ).Count == 0 );
		var nodes = new int[6];
		var joints = new Rig.Joint[6];
		joints[0] = new( -1, default, Vector3.One, null );
		for ( int i = 1; i < nodes.Length; i++ )
		{
			int id = Big( p + 340 + i * 4 );
			if ( id != 0 ) nodes[i] = ReadRoot( id, default ).Node;
			else joints[i] = new( 0, default, Vector3.One, null );
		}
		void Visit( int node, int parent )
		{
			int slot = Array.IndexOf( nodes, node );
			Require( slot > 0 && joints[slot].Model == null );
			var parts = new List<Part>();
			for ( int i = 0; i < NodeInfo( node ).Count; i++ )
			{
				int child = Child( node, i );
				if ( Array.IndexOf( nodes, child ) > 0 ) Visit( child, slot );
				else parts.AddRange( DetailParts( child ) );
			}
			Require( parts.Count > 0 );
			joints[slot] = new( parent, Position( node + 56 ) * PcMeshes.Scale, Vector3.One,
				meshes.BuildModel( $"{name}_{slot}", parts ) );
		}
		Visit( Child( selector, 0 ), 0 );
		for ( int i = 1; i < nodes.Length; i++ ) Require( nodes[i] == 0 || joints[i].Model != null );
		return new Rig( joints, default );
	}
}
