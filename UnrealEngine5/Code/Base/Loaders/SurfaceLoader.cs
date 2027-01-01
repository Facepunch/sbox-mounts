namespace UnrealEngine5;

internal sealed class SurfaceLoader( Package package ) : ResourceLoader<GameMount>
{
	internal float MassPower { get; private set; } = PhysicalMaterialData.DefaultMassPower;

	protected override object Load()
	{
		var source = new PackageData( Host.Pak, package );
		var data = new PhysicalMaterialData( source );
		MassPower = data.RaiseMassToPower;
		var type = Host.SurfaceType( data.SurfaceType );
		var name = source.ObjectName( source.Root );
		var kind = Host.SurfaceName( type ) ?? (name.StartsWith( "PhysMat_" ) ? name[8..] : name);
		var basis = Surface.FindByName( kind.ToLowerInvariant() ) ?? Surface.FindByName( "default" );

		return new Surface
		{
			Description = type ?? name,
			Friction = data.Friction,
			Elasticity = data.Restitution,
			Density = data.Density * 1000f, // g/cm³ to kg/m³
			BaseSurface = basis?.ResourcePath,
			Tags = basis?.Tags,
			AudioSurface = basis?.AudioSurface ?? default,
			SoundCollection = basis?.SoundCollection ?? default,
			PrefabCollection = basis?.PrefabCollection ?? default,
			ScrapeEffects = basis?.ScrapeEffects ?? new Surface.ScrapeEffectData(),
			Splatter = basis?.Splatter ?? new Surface.SplatterData()
		};
	}
}
