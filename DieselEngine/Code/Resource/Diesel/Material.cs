namespace Diesel;

/// <summary>Individual named slots in a Diesel material configuration, loaded on demand.</summary>
sealed class DieselMaterialLoader : ResourceLoader
{
	readonly MapMaterials materials;
	readonly string config;
	readonly ulong material;

	public DieselMaterialLoader( MapMaterials materials, string config, ulong material, string name )
	{
		this.materials = materials;
		this.config = config;
		this.material = material;
		Tags.Add( name );
	}

	protected override object Load() => materials.Resolve( config, material )
		?? throw new InvalidDataException( $"Diesel material {config}/{material:x16} has no visible surface." );
}
