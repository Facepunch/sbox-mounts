using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// DATA29 and DATA30 have separate material tables. Share models only
	// inside this level's staged mesh owner. Never combine LOD branches.
	internal SkyFighters BuildSkyFighters( int number, GameObject world, PcMeshes meshes )
	{
		var groups = ReadGroups();
		bool chase = number == 29;
		var bank = groups.Single( g => g.Type == 0x54696546 );
		Require( number is 29 or 30 && bank.Count == (chase ? 22 : 17) && bank.Stride == 348 );
		var fleet = world.AddComponent<SkyFighters>();
		fleet.Level = number;
		string path = $"sote/sky{number}/fighters/";
		var basis = new Basis( -Vector3.Left, Vector3.Forward, Vector3.Up, default );
		var close = new Model[bank.Count];
		var far = new Model[bank.Count];
		var roles = new int[bank.Count];
		var offsets = new Vector3[chase ? 8 : 0];
		var amplitudes = new Vector4[chase ? 4 : 0];
		for ( int i = 0; i < bank.Count; i++ )
		{
			int p = objectOrigin + bank.Offset + i * bank.Stride;
			int flags = Big( p + 108 );
			Require( flags == (chase ? i < 10 ? 0x40002 : i < 14 ? 0x10010 : 0x30020 :
				i < 7 ? 1 : i < 12 ? 2 : i < 16 ? 0x1004 : 0x5008) );
			roles[i] = flags & 255;
			if ( roles[i] == 16 )
			{
				float F( int field ) => BitConverter.Int32BitsToSingle( Big( p + field ) );
				offsets[(i-10)*2] = Position( p+252, true );
				offsets[(i-10)*2+1] = Position( p+264, true );
				amplitudes[i-10] = new( F(280), F(284), F(292), F(296) );
			}
			int source = chase ? i < 14 ? 0 : 14 : i < 7 ? 0 : i < 12 ? 7 : i < 16 ? 12 : 16;
			if ( source != i )
			{
				close[i] = close[source];
				far[i] = far[source];
				continue;
			}
			int node = ReadModelRoot( bank, i ).Node;
			bool single = roles[i] is 8 or 32;
			Require( NodeInfo( node ).Count == (single ? 1 : 2) );
			Model Make( int slot )
			{
				var pieces = DetailParts( Pointer( Pointer( node + 16 ) + 4 * slot ) );
				return meshes.BuildModel( $"{path}{i}/{slot}", pieces.Select( x => new Part( x.Record, basis.Compose( x.Matrix ) ) ) );
			}
			close[i] = Make( 0 );
			far[i] = single ? close[i] : Make( 1 );
		}
		fleet.Near = close;
		fleet.Far = far;
		fleet.Roles = roles;
		fleet.Offsets = offsets;
		fleet.Weave = amplitudes;
		var blst = groups.Single( g => g.Type == 0x426c7374 );
		Model Bolt( int slot, int expected )
		{
			int p = objectOrigin + blst.Offset + blst.Stride * slot;
			int node = ReadRoot( Big( p+140 ), default ).Node;
			var parts = DetailParts( Pointer( Pointer( node+16 ) ) );
			Require( parts.Count == 1 && parts[0].Record == expected );
			return meshes.BuildEffect( path+"beam"+slot, parts );
		}
		fleet.EnemyBolt = Bolt( chase ? 20 : 16, chase ? 345 : 602 );
		if ( !chase ) fleet.EscortBolt = Bolt( 0, 601 );
		fleet.Blast = ExplosionFrames( meshes, path+"burst", chase ? 21 : 60, 10, 511 );
		return fleet;
	}
}
