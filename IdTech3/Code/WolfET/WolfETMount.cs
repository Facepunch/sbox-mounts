using IdTech3.Formats;

namespace IdTech3;

public sealed class WolfETMount : IdTech3Mount
{
	public override string Ident => "wolfet";
	public override string Title => "Wolfenstein: Enemy Territory";
	protected override long AppId => 1873030;
	protected override string BaseDirectory => "etmain";

	readonly GameProfile _profile = new()
	{
		LightShift = 2,
		SurfaceFlags = SurfaceFlagStyle.Rtcw,
		Has3dSkyboxes = true,
		ActivatedDoors = true
	};
	public override GameProfile Profile => _profile;

	protected override void RegisterGameAssets( MountContext context, GameData game, IReadOnlyList<string> files )
	{
		var body = new MdxBank( game, MdxBank.Body );
		if ( game.Fs.Exists( MdxBank.Body ) )
			context.Add( ResourceType.AnimationGraph, $"{game.Dir}/{SoldierGraph.ResourceName}", new SoldierGraph( game ) );
		foreach ( var path in files )
		{
			switch ( PathUtil.Extension( path ) )
			{
				case ".char":
					context.Add( ResourceType.Model, $"{game.Dir}/{path}", new CharacterLoader( game, path, body ) );
					var team = PathUtil.FileName( PathUtil.Directory( path ) );
					if ( team is "allied" or "axis" )
					{
						var role = PathUtil.StripExtension( PathUtil.FileName( path ) );
						var npc = new SoldierPrefab( game, path, team, role );
						npc.Tags.Add( "npc" );
						context.Add( ResourceType.PrefabFile, $"entities/npcs/{team}_{role}.prefab", npc );
					}
					break;
				case ".mdm": context.Add( ResourceType.Model, $"{game.Dir}/{path}", new MdmModelLoader( game, path, body ) ); break;
				case ".mdx": (path == MdxBank.Body ? body : new MdxBank( game, path )).Register( context ); break;
			}
		}
	}
}
