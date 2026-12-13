namespace Quake;

internal sealed class MapLoader : SceneLoader<GameMount>
{
	public string PakDir { get; init; }
	public string FileName { get; init; }

	private readonly Skill skill;
	private readonly MatchMode mode;
	private MapBuilder.Resources resources;

	public MapLoader( string pakDir, string fileName, Skill skill = Skill.Normal, MatchMode mode = MatchMode.Campaign )
	{
		this.skill = skill;
		this.mode = mode;
		PakDir = pakDir;
		FileName = fileName;

		// hide stuff like b_shell1.bsp which isn't a map, it's a model
		string fn = System.IO.Path.GetFileName( FileName );
		Flags = Flags.WithFlag( ResourceFlags.DeveloperOnly, fn.StartsWith( "b_" ) );
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Scene;
		if ( skill != Skill.Normal || mode != MatchMode.Campaign ) return null;
		return name switch
		{
			"deathmatch.scene" => new MapLoader( PakDir, FileName, mode: MatchMode.Deathmatch ),
			"oneflag.scene" when PakDir.Equals( "rogue", System.StringComparison.OrdinalIgnoreCase ) || PakDir.Equals( "rerelease/rogue", System.StringComparison.OrdinalIgnoreCase ) => new MapLoader( PakDir, FileName, mode: MatchMode.OneFlag ),
			"ctf.scene" => new MapLoader( PakDir, FileName, mode: MatchMode.CaptureTheFlag ),
			"coop.scene" => new MapLoader( PakDir, FileName, Skill.Normal, MatchMode.Cooperative ),
			"coop-easy.scene" => new MapLoader( PakDir, FileName, Skill.Easy, MatchMode.Cooperative ),
			"coop-hard.scene" => new MapLoader( PakDir, FileName, Skill.Hard, MatchMode.Cooperative ),
			"coop-nightmare.scene" => new MapLoader( PakDir, FileName, Skill.Nightmare, MatchMode.Cooperative ),
			"easy.scene" => new MapLoader( PakDir, FileName, Skill.Easy ),
			"hard.scene" => new MapLoader( PakDir, FileName, Skill.Hard ),
			"nightmare.scene" => new MapLoader( PakDir, FileName, Skill.Nightmare ),
			_ => null
		};
	}

	protected override void BuildScene()
	{
		var mapMode = mode;
		if ( mode == MatchMode.Campaign && (PakDir.Equals( "rerelease/ctf", System.StringComparison.OrdinalIgnoreCase )
			|| (PakDir.EndsWith( "rogue", System.StringComparison.OrdinalIgnoreCase ) && FileName.Equals( "maps/ctf1.bsp", System.StringComparison.OrdinalIgnoreCase ))) )
			mapMode = MatchMode.CaptureTheFlag;
		resources = new MapBuilder( Host, PakDir, FileName, skill, mapMode ).Build();
	}

	protected override void OnSceneUnloaded() => resources = null;
}
