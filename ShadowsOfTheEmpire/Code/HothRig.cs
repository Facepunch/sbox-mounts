using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal readonly record struct HothKey( Vector3 Position, Vector3 Angles );
	internal sealed record HothBone( int Parent, float Scale, Model Model, HothKey[] Walk, HothKey[] Fall );
	internal sealed record HothRig( HothBone[] Bones, Zone[] Zones );

	internal HothRig ReadHothWalker( PcMeshes meshes, Action<Model> preview )
	{
		var groups = ReadGroups();
		var actors = groups.Single( x => x.Type == 0x41544154 );
		Require( actors.Stride == 584 && actors.Count == 2 );
		int actor = objectOrigin + actors.Offset;
		var root = ReadRoot( Big( actor + 172 ), Position( actor + 4, true ) );
		int first = Pointer( header + 20 );
		Require( root.Node == first + 108 * 72 && NodeInfo( root.Node ) == (20,3) );
		var parts = new List<Part>[30];
		var parents = new int[30];
		var origins = new Vector3[30];
		var scales = new float[30];
		void Visit( int p, int parent, Basis basis, int depth )
		{
			Require( depth < 16 );
			var (table,count) = NodeInfo( p );
			Require( table is 20 or 24 or 28 or 36 );
			if ( table == 20 )
			{
				int i = (p - first) / 72 - 109;
				Require( i > parent && i < parts.Length && parts[i] == null );
				parts[i] = new();
				parents[i] = parent;
				origins[i] = basis.Apply( Position( p + 56 ) );
				scales[i] = basis.X.x * (i == 24 ? 2.5f : 1);
				parent = i;
				basis = Basis.Identity;
			}
			if ( table == 24 ) basis = basis.Compose( new Basis( Position( p+20 ), Position( p+32 ),
				Position( p+44 ), Position( p+56 ) ) );
			for ( int j = 0; j < count; j++ )
			{
				int child = Pointer( Pointer( p + 16 ) + j * 4 );
				if ( table != 36 ) { Visit( child, parent, basis, depth+1 ); continue; }
				int id = (child - geometry) / 44;
				Require( Record( id ) == child && parent >= 0 );
				if ( id is >= 108 and < 360 && (id - 108) % 63 is 14 or 15 or (>= 41 and <= 44) or 57 or 58 or 62 ) continue;
				parts[parent].Add( new Part( id, basis ) );
			}
		}
		var list = Pointer( root.Node + 16 );
		for ( int i = 0; i < 2; ++i ) Visit( Pointer( list + 4*i ), -1, Basis.Identity, 0 );
		Require( parts.Take(24).Sum( x => x.Count ) == 276 );
		var bones = new HothBone[30];
		for ( int i = 0; i < bones.Length; ++i )
		{
			Model model = parts[i].Count == 0 ? null : meshes.BuildModel( $"sote/spdr/atat/{109+i}", parts[i] );
			bones[i] = new( parents[i], scales[i], model, new HothKey[30], new HothKey[30] );
			Array.Fill( bones[i].Walk, new HothKey( origins[i], default ) );
			Array.Fill( bones[i].Fall, new HothKey( origins[i], default ) );
		}
		// ATAT stores rotation/translation pairs interleaved. Non-root position
		// fields may contain process addresses. Only roots have translation keys.
		var motions = Chains( -2, actors.Offset, 352 ).Concat( Chains( -2, actors.Offset, 392 ) );
		foreach ( int tag in new[] { 0x776c6b72, 0x776b686e, 0x77646965 } )
		{
			var m = motions.First( x => x.Tag == tag );
			Require( m.Frames == 30 );
			var seen = new HashSet<int>();
			for ( int link = m.FirstLink; link != 0; )
			{
				int p = Payload( link, 36 );
				int node = (ReadRoot( Big( p+4 ), default ).Node - first) / 72;
				Require( node is >= 109 and <= 134 && seen.Add( node ) );
				int d = Payload( Big( p-4 ), 116 );
				int i = node - 109;
				var keys = tag == 0x77646965 ? bones[i].Fall : bones[i].Walk;
				for ( int f = 0; f < 30; ++f )
				{
					float Value( int field, float fallback )
					{
						int q = Big( d + field );
						if ( q == 0 ) return fallback;
						Require( q >= d - objectOrigin - 760 && q <= d - objectOrigin - 160 );
						return Sample( m, q, f );
					}
					float Angle( int field ) => Value( field, BitConverter.Int32BitsToSingle( Big( d+field+12 ) ) );
					var pos = origins[i];
					if ( node is 109 or 115 or 133 ) pos = new( Value( 92, pos.x ), Value( 96, pos.y ), Value( 100, pos.z ) );
					keys[f] = new( pos, new Vector3( Angle(68), Angle(72), Angle(76) ) );
				}
				link = Big( p+8 );
			}
			Require( seen.Count == (tag == 0x776b686e ? 6 : 24) );
		}
		var zones = new Zone[6];
		for ( int i = 0; i < zones.Length; i++ )
		{
			int link = i == 5 ? actors.Offset : Big( actor + 468 + 4*i );
			int p = Payload( link, 128 );
			Require( i == 5 || Resolve( groups, link ).Type == 0x45536864 && Big( p+124 ) == actors.Offset );
			float F( int offset ) => BitConverter.Int32BitsToSingle( Big( p+offset ) );
			zones[i] = new( (i == 5 ? Vector3.Zero : Position( p+112, true )) + Vector3.Up * F(100), F(92), F(104)-F(100) );
			Require( zones[i].Radius > 0 && zones[i].Height > 0 );
		}
		preview( StandingWalker( meshes, bones, parts ) );
		return new( bones, zones );
	}
}
