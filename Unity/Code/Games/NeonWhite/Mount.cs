namespace Unity.NeonWhite;

public sealed class Mount : GameMount
{
    public override string Ident => "neonwhite";
    public override string Title => "Neon White";
    public override long? SteamAppId => 1533420;
    protected override string DataFolder => "Neon White_Data";

//    enum Layer
//    {
//        OnlyCollideCat = 3,
//        PortalOnly = 7,
//        AnimalNpc = 8,
//        Triggers = 12,
//        InvisibleCollider = 19,
//        Animal = 20,
//        NavBlock = 21,
//        Detail = 22,
//        CatBones = 26,
//        PhotoModeUI = 27,
//        EditorOnly = 31
//    }
//
    readonly HashSet<string> added = [];

    internal override void OnModel( MountContext context, ObjectRef obj, string name, string parent, ModelLoader loader )
    {
        if ( loader.IsCharacter && Cast.Of( $"/{parent}/{name}" ) is { } member )
        {
            npcs.Add( loader.Path );
            if ( member.Name == "kitty" && kitty.IsNull ) kitty = obj;
            Add( context, "npc", member.Name, new CityNpcPrefab( member, loader.Path ) );
        }
        else if ( CityItems.ByObject.TryGetValue( name, out var item ) )
        {
            Add( context, "item", item.Name, new CityItemPrefab( item, loader.Path ) );
        }
    }

    void Add( MountContext context, string kind, string name, ResourceLoader loader )
    {
        if ( !added.Add( name ) ) return;
        loader.Tags.Add( kind );
        context.Add( ResourceType.PrefabFile, $"entities/{kind}s/{name}", loader );
    }

    protected override void Shutdown()
    {
        npcs.Clear();
        added.Clear();
        sounds = null;
        hats = null;
        base.Shutdown();
    }

    internal static Mount Current => Sandbox.Mounting.Directory.Get( "neonwhite" ) as Mount;

    ILookup<string, ResourceLoader> sounds;
    ResourceLoader[] hats;

    internal ResourceLoader[] Hats => hats ??= [.. GetAll( ResourceType.Model ).Where( r => r.Name.StartsWith( "hat_", StringComparison.Ordinal ) )];

    internal string SoundPath( string name )
    {
        sounds ??= GetAll( ResourceType.Sound ).ToLookup( r => SoundGroup( r.Name ) );
        var options = sounds[SoundGroup( name )];
        if ( options.Count() == 0 ) return null;
        return options.ElementAt( Game.Random.Int( options.Count() - 1 ) ).Path;

        static string SoundGroup( string value ) => value.AsSpan().TrimEnd( " _0123456789" ).ToString();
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

    internal override bool IsMap( string scene ) => scene.StartsWith( "Level_", StringComparison.Ordinal );

//    internal override bool IsPlayerStart( SceneNode node ) => node.Name is "CatPlayerSpawner_MAIN" or "CatPlayerSpawner"; < Remove Cat related, but may still be usefull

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
