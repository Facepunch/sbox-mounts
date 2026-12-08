using System;

namespace Source1.Doi;

/// <summary>
/// Day of Infamy. A Source 1 game whose content lives in the <c>doi</c> folder: its own VPKs first, then the
/// <c>content</c> VPKs holding assets imported from CS:GO, DoD:S, L4D2 and Portal 2, then loose files, which is
/// the order of its gameinfo.txt search paths.
/// </summary>
public sealed partial class Mount : SourceGameMount
{
	protected override string ContentDirectory => "doi";
	public override string Ident => "doi";
	public override string Title => "Day of Infamy";
	public override long AppId => 447820;

	// Maps place spawns with ins_spawnpoint; a few also carry a plain info_player_start.
	internal override IEnumerable<string> PlayerStartClasses => ["info_player_start", "ins_spawnpoint"];

	// Its static props use the 76-byte records of later Source games, with a tint.
	internal override BspFormat CreateMapFormat() => new MapFormat();

	private sealed class MapFormat : Valve.LaterMapFormat
	{
		// Its triage tents and some market barrels record black as their colour, and are drawn untinted. Their materials tint by base
		// alpha, so taken as written the tents come out black.
		internal override Color StaticPropTint( Color recorded ) => recorded.r == 0 && recorded.g == 0 && recorded.b == 0 ? Color.White : recorded;
	}

	// Foliage, weapon caches, walls that can be blown apart and bells are entities of its own. They stand as their models, without
	// the gameplay.
	internal override bool IsMapProp( string className ) =>
		className is "prop_foliage" or "prop_explosive" or "prop_destructible" or "prop_bell" or "doi_bell";

	// Parts a weapon wears that carry a piece on a bone of their own, which the weapon's skeleton lacks. The pieces never move, but
	// merged onto the weapon the engine places such a bone differently from one frame to the next under the viewmodel's squeeze, which
	// shifted the M1 carbines' rear sight off its front sight.
	private static readonly (string Part, string Bone)[] LoosePieces =
	[
		("/a_iron_m1a1_s.mdl", "ClosedSight"), ("/a_magazine_m1a1_15.mdl", "Magazine_def"),
		("/a_thompson_mag_20.mdl", "MAG_20"), ("/a_warhead_bazooka_1.mdl", "R_1"),
	];

	internal override bool SkinsToParent( string modelPath, string bone ) => LoosePieces.Any( x =>
		bone.Equals( x.Bone, StringComparison.OrdinalIgnoreCase ) && modelPath.Contains( x.Part, StringComparison.OrdinalIgnoreCase ) );

	// The game has lit shaders of its own. "SurfaceGGX", on viewmodel hands and character models, takes the usual base, bump and phong
	// parameters. "WorldGGX", on many map surfaces, takes the usual base, bump, environment map and two-texture blend ones. Their
	// roughness settings have no equivalent here and are not read.
	internal override string ResolveShader( string shader ) => shader switch
	{
		"surfaceggx" => "vertexlitgeneric",
		"worldggx" => "lightmappedgeneric",
		_ => shader
	};

	// A few of the game's materials ask for things the shared reader refuses a whole material over. Those parameters are left out.
	internal override IReadOnlyDictionary<string, string> ResolveParameters( string shader, IReadOnlyDictionary<string, string> parameters )
	{
		var ignored = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		// "WorldGGX" materials, the game's two-texture blends and the copies a map compiles from them set "$envmapsphere" beside the
		// map's own cubemaps, which the shared shader takes to mean a flat sphere map. A real sphere map is still read as one without it.
		if ( shader is "worldggx" or "lightmappedgeneric" or "worldvertextransition" ) ignored.Add( "$envmapsphere" );
		// A pillar's bump transform is missing a number.
		if ( !IsTransform( parameters, "$bumptransform" ) ) ignored.Add( "$bumptransform" );
		// A curtain's lit windows ask for both a tint and a glow from the base alpha. The glow has a mask of its own, so the tint goes.
		if ( shader == "vertexlitgeneric" && parameters.ContainsKey( "$selfillum" ) && parameters.ContainsKey( "$selfillummask" ) ) ignored.Add( "$blendtintbybasealpha" );
		// "SurfaceGGX" has no phong. Its materials still list phong settings, with boosts as high as 80 and tints from other games' tanks,
		// and its "$phongexponenttexture" is a gloss and metalness mask. Read as Source phong they turn every vehicle into polished gold.
		if ( shader == "surfaceggx" )
			foreach ( var key in parameters.Keys.Where( x => x.StartsWith( "$phong", StringComparison.OrdinalIgnoreCase ) ) ) ignored.Add( key );

		return !ignored.Any( parameters.ContainsKey ) ? parameters
			: parameters.Where( x => !ignored.Contains( x.Key ) ).ToDictionary( x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase );
	}

	static bool IsTransform( IReadOnlyDictionary<string, string> parameters, string key )
	{
		try
		{
			new VmtParameters( parameters, key ).Transform( key );
			return true;
		}
		catch ( InvalidDataException )
		{
			return false;
		}
	}

	// A soldier's voice is a unit, such as "American01" or "Scottish". Its lines are the sound events "Voice_Response_<unit>.<Line>",
	// numbered for their variants, and the callouts of its radial menu, "Radial_<unit>.UnSupp_<Call>". DOI announces an enemy by the
	// compass direction it is in, which fills {1} (see VoiceSuffix).
	protected internal override string[] VoicePatterns( string prefix, VoiceLine line ) => line switch
	{
		VoiceLine.Alert or VoiceLine.AlertNpc => ["Radial_{0}.UnSupp_EnemySpotted_{1}"],
		VoiceLine.Pain => ["Voice_Response_{0}.Wounded"],
		VoiceLine.Death => ["Voice_Response_{0}.Death"],
		VoiceLine.Reload => ["Voice_Response_{0}.Reloading"],
		VoiceLine.Grenade => ["Voice_Response_{0}.GrenadeSpotted"],
		VoiceLine.Fear => ["Voice_Response_{0}.UnderSuppression"],
		VoiceLine.Idle or VoiceLine.Greet => ["Voice_Response_{0}.StatusReportImFine"],
		VoiceLine.Assault => ["Voice_Response_{0}.MeleeCharged"],
		VoiceLine.Kick => ["Voice_Response_{0}.Melee"],
		VoiceLine.Kill => ["Radial_{0}.UnSupp_EnemyDown"],
		VoiceLine.Follow => ["Radial_{0}.UnSupp_Go"],
		VoiceLine.Unfollow => ["Radial_{0}.UnSupp_HoldPosition"],
		_ => []
	};

	private protected override IEnumerable<ContentSource> FindContent( InitializeContext context )
	{
		var fs = context.GetFileSystem( AppId );
		if ( fs?.FileExists( $"{ContentDirectory}/gameinfo.txt" ) != true )
			return null;

		var sources = new List<ContentSource>();
		foreach ( var folder in new[] { ContentDirectory, $"{ContentDirectory}/content" } )
		{
			if ( !fs.DirectoryExists( folder ) ) continue;
			foreach ( var name in fs.FindFile( folder, "*_dir.vpk" ).Order( StringComparer.OrdinalIgnoreCase ) )
				sources.Add( new( fs, $"{folder}/{name}", true ) );
		}
		sources.Add( new( fs, ContentDirectory, false ) );
		return sources;
	}
}
