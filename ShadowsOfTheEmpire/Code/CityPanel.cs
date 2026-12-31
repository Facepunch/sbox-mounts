using Sandbox;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Split only visible records, after collision indexing. The two tag 18
	// interaction faces remain distinct from the visible panel.
	internal void BuildCityPanels( Region[] regions, PcMeshes meshes, GameObject world, string name, HashSet<int> visible, bool sewer = false )
	{
		var groups = ReadGroups();
		if ( sewer )
		{
			// DATA25 starts with these Show destinations already hidden. Only
			// the tag 9 draw list changes. Their static floors remain intact.
			var split = new HashSet<int>();
			foreach ( var action in ReadActions() )
			{
				if ( action.Opcode != 0x53686f77 ) continue;
				int id = action.Operand;
				if ( !split.Add( id ) ) continue;
				var records = GeometryFor( regions[id], 9 ).Distinct().ToArray();
				foreach ( int r in records ) Require( visible.Remove( r ) );
				var target = new GameObject( true, $"Sewer region {id}" ) { Parent = world };
				target.AddComponent<SewerSurface>().Region = id;
				var renderer = target.AddComponent<ModelRenderer>( false );
				renderer.Model = meshes.BuildModel( $"{name}/region{id}", records.Select( r => new Part( r, Basis.Identity ) ) );
			}
		}
		foreach ( var region in regions )
		{
			// DATA20 R30 has a tag 19 texture controller but no input receiver.
			if ( !region.Tags.Contains( 18 ) || !region.Tags.Contains( 20 ) ) continue;
			int link = region.Value( 19 );
			var target = Resolve( groups, link );
			int owner = Payload( link, 388 );
			int regionAddress = Payload( Big( owner + 96 ), 52 );
			Require( target.Type == 0x496e666f && region.Value( 20 ) == link &&
				Big( regionAddress - 4 ) == region.Id && region.Value( 22 ) >> 24 == 7 );
			int material = Pointer( header + 44 ) + 12 * (region.Value( 22 ) & 0xffffff);
			Require( material <= data.Length - 12 );
			int record = GeometryFor( region, 9 ).Single( id =>
				Word( Record( id ) + 36 ) != 0 && Pointer( Record( id ) + 36 ) == material );
			Require( visible.Remove( record ) );
			int frames = Payload( region.Value( 21 ), 4 );
			Model Frame( int index )
			{
				int reference = Big( frames - 4 + index * 4 );
				int descriptor = Pointer( header + 48 ) + 16 * (reference & 0xffffff);
				Require( reference >> 24 == 8 && descriptor + 16 <= Pointer( header + 20 ) );
				int id = Word( descriptor + 8 );
				Require( index != 0 || Picture( record ) == id );
				return meshes.BuildModel( $"{name}/switch{target.Index}_{index}", [new Part( record, Basis.Identity )], id );
			}
			var obj = new GameObject( true, $"City panel {target.Index}" ) { Parent = world };
			var panel = obj.AddComponent<CityPanel>();
			panel.Index = target.Index;
			panel.Region = region.Id;
			panel.Rest = Frame( 0 );
			panel.Pressed = Frame( 1 );
			obj.AddComponent<ModelRenderer>().Model = panel.Rest;
		}
	}
}

// Both frames are inspectable. Only a verified controller may change a live panel.
public sealed class CityPanel : Component
{
	[Property] public int Index { get; set; }
	[Property] public int Region { get; set; }
	[Property] public Model Rest { get; set; }
	[Property] public Model Pressed { get; set; }
}
