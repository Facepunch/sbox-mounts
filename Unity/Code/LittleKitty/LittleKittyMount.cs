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
		AnimalNpc = 8,
		Triggers = 12,
		InvisibleCollider = 19,
		Animal = 20,
		NavBlock = 21,
		Detail = 22,
		CatBones = 26,
		PhotoModeUI = 27,
		EditorOnly = 31
	}

	private protected override void AddEntities( MountContext context, SceneNode node, string model )
	{
		var path = "/" + ModelName( node.ToString() );
		if ( model.Contains( "/characters/" ) && Cast.Of( path ) is { } member )
		{
			npcs.Add( model );
			AddEntity( context, "npc", member.Name, new CityNpcPrefab( member, model ) );
			if ( member.Name == "kitty" ) (kitty, kittyClips) = (node, null);
		}
		foreach ( var item in CityItems.All )
			if ( path.EndsWith( "/" + item.Object, StringComparison.Ordinal ) )
				AddEntity( context, "item", item.Name, new CityItemPrefab( item, model ) );
	}

	SceneNode kitty;
	AnimationData[] kittyClips;

	internal override IEnumerable<AnimationData> MoreClips( SceneNode character )
	{
		if ( kitty is null || Cast.Of( "/" + ModelName( character.ToString() ) )?.Species.Name != "cat" ) return [];
		return kittyClips ??= [.. CharacterLoader.Clips( kitty ).Select( c => c.Clip ).Where( c => Cast.SharedClips.Contains( c.Name ) )];
	}

	/// <summary>Where the script that breaks props keeps its pieces.</summary>
	const int PiecesField = 156;

	internal override ObjectRef PiecesOf( SceneNode node )
	{
		foreach ( var component in node.Components )
		{
			if ( component.Class != ClassId.MonoBehaviour || ScriptData.Read( component ) is not { Name: "PreFracturedGeometry" } script ) continue;
			script.Fields.Skip( PiecesField );
			return script.Fields.Reference();
		}
		return default;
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

	/// <summary>Parts of the names of invisible walls. They're on the same layers as trees and stairs.</summary>
	static readonly string[] Blockers =
	[
		"OutOfBoundsBlockers", "Bridge2Blocker", "FenceBAlocker", "TreeBlocker", "Ball Blocker", "BlockBall", "ballcollider", "TopCollider",
		"TrainTracks_Part_B/Rotated Box Collider", "HumanOnGround", "Talker", "CameraLook"
	];

	internal override bool IsPassable( SceneNode node ) => (Layer)node.Layer is Layer.OnlyCollideCat or Layer.AnimalNpc or Layer.Triggers or Layer.Animal
		or Layer.NavBlock or Layer.CatBones or Layer.PhotoModeUI or Layer.EditorOnly || Blockers.Any( node.ToString().Contains );

	readonly HashSet<string> npcs = [];
	internal override bool IsNpc( string model ) => npcs.Contains( model );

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
