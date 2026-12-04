namespace Diesel;

[AssetType( Name = "PAYDAY Decal Library", Extension = "pddecals", Category = "Effects" )]
public sealed class PaydayDecalLibrary : GameResource
{
	public string SourceXml { get; set; }
	public string[] DecalNames { get; set; } = [];
}

sealed class PaydayDecalLibraryLoader : ResourceLoader<PaydayMount>
{
	protected override object Load() => new PaydayDecalLibrary
	{
		SourceXml = Host.DecalCatalog.SourceXml,
		DecalNames = Host.DecalCatalog.Entries.Keys.ToArray()
	};
}

sealed class PaydayDecalLoader( DecalCatalog.Entry entry, int variant ) : ResourceLoader<PaydayMount>
{
	protected override object Load()
	{
		return new DecalDefinition
		{
			ColorTexture = Host.DecalTexture( entry.Color, entry.Rects[variant], false, entry.Opacity ),
			NormalTexture = string.IsNullOrEmpty( entry.Normal ) ? null : Host.DecalTexture( entry.Normal, entry.Rects[variant], true ),
			Width = entry.MinSize.x, Height = entry.MinSize.y
		};
	}
}

sealed class PaydayDecalPrefabLoader( DecalCatalog.Entry entry ) : ResourceLoader<PaydayMount>
{
	PrefabFile prefab;
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, entry.Name );
			var decal = root.AddComponent<PaydayDecal>();
			decal.DecalName = entry.Name;
			decal.Permanent = entry.Name.StartsWith( "environment/" );
		}
		return prefab = builder.Create();
	}
	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab ); prefab = null;
		base.Shutdown();
	}
}
