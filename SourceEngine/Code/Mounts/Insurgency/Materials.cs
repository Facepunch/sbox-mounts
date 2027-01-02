using System;

namespace Source1.Insurgency;

public sealed partial class Mount
{
	internal override IEnumerable<(string Path, string Target)> ContentAliases =>
	[
		// rev_floor_blend_3 names the wrong folder for its second normal map.
		("materials/maps/metal/mog_wood_n.vtf", "materials/maps/market/mog_wood_n.vtf"),
		// Both framing board models refer to a second skin absent from the base VPK.
		("materials/models/static_props/prop_framing_boards_b.vmt", "materials/models/static_props/prop_framing_boards.vmt")
	];

	internal override VmtParameters MaterialParameters( string path, string shader, IReadOnlyDictionary<string, string> values )
	{
		var parameters = base.MaterialParameters( path, shader, values );
		if ( shader is not ("vertexlitgeneric" or "unlitgeneric" or "lightmappedgeneric" or "worldvertextransition") )
			return parameters;

		Dictionary<string, string> changes = null;

		// Map patches can replace env_cubemap with a baked cube but inherit the old sphere flag.
		// The surface loader already selects 2D vs cube from the VTF itself.
		if ( !string.IsNullOrWhiteSpace( parameters.String( "$envmap" ) ) )
		{
			if ( parameters.Boolean( "$envmapsphere" ) )
				Set( "$envmapsphere", "0" );

			// Preserve channel ratios while limiting the peak before the shader's gamma conversion.
			var tint = parameters.Vector( "$envmaptint", Vector3.One );
			var peak = Math.Max( tint.x, Math.Max( tint.y, tint.z ) );
			if ( peak > 1 )
			{
				tint /= peak;
				Set( "$envmaptint", FormattableString.Invariant( $"[{tint.x} {tint.y} {tint.z}]" ) );
			}
		}

		// Ministry lobby lights use alpha for the emissive mask or the cutout.
		if ( shader is ("vertexlitgeneric" or "unlitgeneric") && parameters.Boolean( "$blendtintbybasealpha" )
			&& (parameters.Boolean( "$selfillum" ) || parameters.Boolean( "$alphatest" )) )
			Set( "$blendtintbybasealpha", "0" );

		return changes is null ? parameters : new VmtParameters( changes, path );

		void Set( string key, string value )
		{
			changes ??= new Dictionary<string, string>( values, StringComparer.OrdinalIgnoreCase );
			changes[key] = value;
		}
	}
}
