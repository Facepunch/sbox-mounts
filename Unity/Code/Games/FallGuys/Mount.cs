using static Unity.SerializedFile;

namespace Unity.FallGuys;

public sealed class Mount : GameMount
{
    public override string Ident => "fallguys";
    public override string Title => "Fall Guys";
    public override long? SteamAppId => 1097150;
    protected override string DataFolder => "FallGuys_client_game_Data";

	internal bool CostumesEnabled = false;
	internal bool FilterPlayerAnimations = true;

    internal override bool GenerateRagdolls => true;

	internal override bool IsMap( string scene ) {
		if( scene.Contains("Boot") ) return false;
		if ( !scene.Contains( "FallGuy" ) ) return false;
		if ( scene.Contains( "BlueJay" ) ) return false;
		return true;
	}

	string[] _bundles = [];

	internal override IEnumerable<string> BundleFiles( BaseFileSystem files )
	{
		var prefix = $"{DataFolder}/";
		_bundles = files.FindFile( "", "*.bundle", true )
			.Select( f => f.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ? f[prefix.Length..] : f )
			.Where( f => !f.EndsWith( "catalog.bundle", StringComparison.OrdinalIgnoreCase ) )
			.Distinct( StringComparer.OrdinalIgnoreCase )
			.ToArray();

		return _bundles;
	}

	internal bool isCostume( string name, bool isPiece ) => name.StartsWith( "CH_" ) 
		&& ( (name.Contains( "_Top" ) || name.Contains( "_Bottom" )) 
		|| ( !isPiece && ( name.Contains( "_MO" ) || name.Contains ( "_LOD" ) || name.Contains( "_Full" ) ) ) );

	internal override bool IsModel( string name )
	{
		if ( isCostume( name, false ) && !CostumesEnabled ) return false;
		if ( name.Contains( "CH_FallGuy" ) ) return false;
		if ( name.Contains( "BlueJay" ) ) return false;
		return true;
	}

	ObjectRef baseCharacter;
	readonly List<(ObjectRef Asset, string Name)> pendingCostumes = [];

	internal override void OnModel( MountContext context, ObjectRef obj, string name, string parent, ModelLoader loader )
	{
		if ( name.Equals( "PB_UI_Character" ) && CostumesEnabled )
		{
			baseCharacter = obj;
			foreach ( var (asset, costumeName) in pendingCostumes )
				AddCostume( context, asset, costumeName );
			pendingCostumes.Clear();
			return;
		}

		if ( isCostume( name, true ) && CostumesEnabled )
		{
			if ( baseCharacter.IsNull )
				pendingCostumes.Add( (obj, name) );
			else
				AddCostume( context, obj, name );
		}
	}

	void AddCostume( MountContext context, ObjectRef costumeAsset, string name )
	{
		context.Add( ResourceType.Model, $"costumes/{name}", new CostumeLoader( costumeAsset, baseCharacter, ResourceIndex.Kind.Character ) );
	}

	internal override Material CreateMaterial( string path, MaterialData data )
	{
		var shader = ShaderName( data.Shader );

		// No shader names, so we have to assume.
		if ( data.Colors.Keys.Contains( "_TeamColor" ) )
		{
			return FallGuyCostumeMaterial.Create( this, path, data );
		}else if ( data.Textures.Keys.Contains( "_BodyMask" ) )
		{
			return FallGuyMaterial.Create( this, path, data );
		}
		else
		{
			return FallGuyEnvMaterial.Create( this, path, data );
		}
	}

	List<String> playerAnims = new()
	{
		"ArmWave_End",
		"ArmWave_Loop",
		"ArmWave_Start",
		"Attempting_Grab_Run_A",
		"Carrying_",
		"CostumeChangeLooking",
		"Dive",
		"Fall_A",
		"Getup",
		"Grab_Hands",
		"Hang_",
		"Idle_",
		"Jump_",
		"Landing_",
		"Loading_",
		"Mantle_",
		"Pushing_",
		"Ragdoll_A",
		"_Roll",
		"_Run_",
		"_Strafe",
		"StumbleBackwards_",
		"_Trapeze",
		"_Walk_"
	};

	List<AnimationData> cachedClips;
	internal override IEnumerable<AnimationData> MoreClips( SceneNode character )
	{
		// 'PB_UI_Character' has more animations than the others it seems.
		if ( !character.Name.Contains( "FallGuy", StringComparison.OrdinalIgnoreCase ) && !character.Name.Equals( "PB_UI_Character", StringComparison.OrdinalIgnoreCase ) )
			return [];

		cachedClips ??= LoadAllClips();
		return cachedClips;
	}

	List<AnimationData> LoadAllClips()
	{
		var result = new List<AnimationData>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		var files = BundledFiles.Length > 0
			? BundledFiles
			: _bundles;

		foreach ( var path in files )
		{
			if ( Data.File( path ) is not { } file ) continue;

			Dictionary<long, ObjectInfo> objects = file.Objects;

			foreach ( var (id, info) in objects )
			{
				if ( info.Class != ClassId.AnimationClip ) continue;

				var name = file.Header( id ).String();
				if ( string.IsNullOrWhiteSpace( name ) || !seen.Add( name ) ) continue;

				try
				{
					var clip = new AnimationData( new( file, id ) );
					if ( !clip.Name.StartsWith( "FG_" ) 
						|| ( FilterPlayerAnimations && !playerAnims.Any( anim => clip.Name.Contains(anim) ) ) ) continue;
					result.Add( clip );
				}
				catch ( Exception ex )
				{
					Log.Trace( ex.Message );
				}
			}
		}
		return result;
	}

	internal override void ConfigureSky( GameObject sky, RenderSettingsData settings )
	{
		var ambients = sky.Scene.GetAllComponents<AmbientLight>();

		foreach ( var ambient in ambients )
		{
			if ( !float.IsFinite( ambient.Color.r ) || !float.IsFinite( ambient.Color.g ) || !float.IsFinite( ambient.Color.b )
				|| (ambient.Color.r <= 0.01f && ambient.Color.g <= 0.01f && ambient.Color.b <= 0.01f) )
			{
				ambient.Color = new Color( 0.4f, 0.42f, 0.48f );
			}
		}
	}

	internal override bool IsPlayerStart( SceneNode node )
	{
		var nodeName = node.Name ?? "";
		return nodeName.Contains( "SP_StartingPositions", StringComparison.OrdinalIgnoreCase );
	}
}
