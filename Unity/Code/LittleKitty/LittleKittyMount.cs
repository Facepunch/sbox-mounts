namespace Unity;

public sealed class LittleKittyMount : GameMount
{
	public override string Ident => "littlekitty";
	public override string Title => "Little Kitty, Big City";
	protected override long AppId => 1177980;
	protected override string DataFolder => "Little Kitty, Big City_Data";

	enum Layer
	{
		OnlyCollideCat = 3,
		PortalOnly = 7,
		Triggers = 12,
		InvisibleCollider = 19,
		NavBlock = 21,
		Detail = 22,
		CatBones = 26,
		PhotoModeUI = 27,
		EditorOnly = 31
	}

	protected override bool IsMap( string scene ) => scene.StartsWith( "Level_", StringComparison.Ordinal );

	protected override string MapTitle( string scene ) => scene switch
	{
		"Level_X" => "Big City",
		"Level_X_DLC1" => "Big City (DLC)",
		_ => scene
	};

	internal override bool IsHidden( int layer ) => (Layer)layer is Layer.OnlyCollideCat or Layer.PortalOnly or Layer.Triggers or Layer.InvisibleCollider
		or Layer.NavBlock or Layer.Detail or Layer.CatBones or Layer.PhotoModeUI or Layer.EditorOnly;

	internal override bool IsMarker( string material ) => material is "Trigger" or "Tools_Trigger";

	internal override bool IsPassable( int layer ) => (Layer)layer is Layer.Triggers or Layer.NavBlock or Layer.CatBones or Layer.PhotoModeUI or Layer.EditorOnly;
	internal override bool IsPlayerStart( SceneNode node ) => node.Name is "CatPlayerSpawner_MAIN" or "CatPlayerSpawner";

	internal override string SurfaceName( string material ) => material switch
	{
		"Wood" or "Wood_Creaky" or "Wood_Solid" => "wood",
		"Metal_Hollow" => "metal.sheet",
		"Metal_Slide" or "Metal_Solid" => "metal",
		"Cardboard" => "cardboard",
		"Cloth" => "fabric",
		"Dirt" or "Sand" => "dirt",
		"Grass" => "grass",
		"Water" => "water",
		"Plastic" or "Keyboard" or "GolfBall" => "plastic",
		"BeachBall" or "SoccerBall" => "rubber",
		"FlowerPot" => "ceramic",
		"Cat_Body" => "flesh",
		_ => "default"
	};

	internal override Material CreateMaterial( string path, MaterialData data ) => ShaderName( data.Shader ) switch
	{
		"LKBC/lkbc_default" => LittleKittyMaterial.Create( this, path, data ),
		"URPWater/Standard" => LittleKittyMaterial.CreateWater( this, path, data ),
		_ => base.CreateMaterial( path, data )
	};
}
