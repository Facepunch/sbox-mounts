namespace Source1;

public abstract partial class SourceGameMount
{
	internal virtual SourceViewModel AddWeaponViewModel( GameObject root ) => root.AddComponent<SourceViewModel>();

	/// <summary>Registers the <see cref="Entities"/> of this game whose art is installed, each built when first loaded.</summary>
	private protected virtual IEnumerable<EntityDefinition> WeaponDefinitions( IEnumerable<SourceModelWeaponData> scripts ) => [];

	private void MountEntities( MountContext context, FileIndex files )
	{
		bool HasModel( string path ) => GetByPath( $"mount://{Ident}/{path}.vmdl" ) is not null;
		foreach ( var entity in Entities.Available( Ident, HasModel, WeaponDefinitions( files.Weapons.Values.SelectMany( x => x ).Distinct() ) ) )
		{
			var loader = new PrefabLoader( entity );
			if ( entity.Tag is { } tag )
				loader.Tags.Add( tag );
			context.Add( ResourceType.PrefabFile, entity.RelativePath, loader );
		}
	}
}
