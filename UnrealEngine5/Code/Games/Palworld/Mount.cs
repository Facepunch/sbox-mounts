namespace UnrealEngine5.Palworld;

public sealed class Mount : GameMount
{
	public override string Ident => "palworld";
	public override string Title => "Palworld";
	public override long? SteamAppId => 1623730;

	protected override string Archive => "Pal/Content/Paks/Pal-Windows.pak";
	protected override string Project => "Pal";

	internal override string SurfaceName( string type ) => type switch
	{
		"Ground" => "dirt",
		"Coin" => "metal",
		"BridgeCreak" => "wood",
		"Tatami" => "fabric",
		_ => type
	};

	// Stock resources and plugin content used by the game.
	internal override string SharedPackage( string path, string type ) => path switch
	{
		_ when type == "PhysicalMaterial" && path.StartsWith( "/Engine/", StringComparison.Ordinal )
			=> "Engine/Content/" + path["/Engine/".Length..],
		"/Engine/EngineMaterials/WorldGridMaterial" or "/Engine/EngineMaterials/DefaultMaterial"
			or "/Engine/EngineMaterials/T_Default_Material_Grid_M" or "/Engine/EngineMaterials/T_Default_Material_Grid_N"
			or "/Engine/BasicShapes/BasicShapeMaterial" or "/Engine/EngineSky/M_Sky_Panning_Clouds2"
			or "/Engine/EngineSky/T_Sky_Blue" or "/Engine/EngineSky/T_Sky_Clouds_M" or "/Engine/EngineSky/T_Sky_Stars"
			=> "Engine/Content/" + path["/Engine/".Length..],
		"/Water/DefaultPhysMat" => "Engine/Plugins/Experimental/Water/Content/DefaultPhysMat",
		"/HoudiniEngine/houdini_default_material" or "/HoudiniEngine/MI_pal_b05_houdini_default_material"
			=> "Pal/Plugins/HoudiniEngine/Content/" + path["/HoudiniEngine/".Length..],
		_ => null
	};

	internal override Material CreateMaterial( string path, MaterialData data ) => new MaterialInstance( this, data ).Create( path );
}
