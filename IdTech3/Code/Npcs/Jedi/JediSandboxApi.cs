namespace IdTech3.jedi;

/// <summary>Game-neutral entry points for the optional Sandbox tools.</summary>
[Hide]
public sealed class JediSandboxApi : Component
{
	public static string CatalogJson()
	{
		var mount = Sandbox.Mounting.Directory.Get( "jediacademy" ) as JediAcademyMount;
		var profiles = JediBotCatalog.Load( mount );
		return Json.Serialize( new
		{
			Profiles = profiles.Select( p => new { p.Id, p.Name, p.Model, p.ModelPath,
				Reactions = Enumerable.Range( 1, 5 ).Select( p.ReactionMilliseconds ).ToArray(),
				AimErrors = Enumerable.Range( 1, 5 ).Select( p.AimErrorDegrees ).ToArray() } ).ToArray(),
			Weapons = JediWeapons.All.Select( w => new { w.Id, w.Title, w.PrefabPath } ).ToArray(),
			Presets = JediNpcPresets.Academy.Select( p => new { p.Name, p.PrefabPath } ).ToArray(),
			AllowedWeapons = JediNpcTemplate.AllowedWeapons
		} );
	}

	public static BBox NpcHull() => JediNpc.Hull;

	public static PrefabFile BuildNpcPrefabJson( string json, string path )
	{
		var mount = Sandbox.Mounting.Directory.Get( "jediacademy" ) as JediAcademyMount;
		var profiles = JediBotCatalog.Load( mount );
		var template = Json.Deserialize<JediNpcTemplate>( json ) ?? throw new InvalidDataException( "Invalid NPC template." );
		template.Validate( profiles );
		return JediNpcPrefabs.BuildPrefab( template, profiles.Single( p => p.Id == template.ProfileId ), path );
	}

	public static void SetSearchAndDestroy( GameObject root, bool enabled )
	{
		if ( !Networking.IsHost || !root.IsValid() )
			return;
		foreach ( var npc in root.GetComponentsInChildren<JediNpc>( true ) )
			npc.SearchAndDestroy = enabled;
	}
}
