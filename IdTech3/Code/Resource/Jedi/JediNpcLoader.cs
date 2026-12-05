namespace IdTech3.jedi;

internal sealed class JediNpcLoader( JediNpcPreset preset, string weaponPath = null ) : ResourceLoader<JediMount>
{
	private PrefabFile prefab;
	protected override async Task<object> LoadAsync()
	{
		var academy = Host as JediAcademyMount ?? await Sandbox.Mounting.Directory.Mount( "jediacademy" ) as JediAcademyMount;
		if ( academy?.IsMounted != true )
			return null;
		var profiles = JediBotCatalog.Load( academy );
		var profile = profiles.FirstOrDefault( p => p.Model == preset.Model );
		if ( profile == null )
			return null;

		var template = preset.Template( profiles );
		string group = Host is JediOutcastMount ? "Jedi Outcast" : "Jedi Academy";
		return prefab = JediNpcPrefabs.BuildPrefab( template, profile with { ModelMount = Host.Ident }, Path, true, weaponPath, group );
	}
	protected override void Shutdown()
	{
		if ( prefab != null )
			PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
