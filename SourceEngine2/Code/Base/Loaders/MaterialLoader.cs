using Sandbox;
using Sandbox.Mounting;

namespace SourceEngine2.Base;

sealed class MaterialLoader( Content content, string file ) : ResourceLoader<GameMount>, ITextureSource
{
	Texture ITextureSource.ResolveTexture( string path ) => content.FindDependency( path, ResourceType.Texture ) is { } uri ? Texture.Load( uri, false ) : null;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.GameResource;
		return name == "projected.decal" ? new ProjectedDecalLoader() : null;
	}

	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes ) return null;
		var data = CompiledMaterial.Read( bytes );
		var material = data.Create( Path, Host.ResolveShader( data.Shader ), this );
		if ( material is null ) return null;

		// A runtime material has no compiled shader flags. Lit draws use the map's
		// probes unless the material opts out or the draw has its own baked lighting.
		if ( material.GetFeature( "F_UNLIT" ) == 0 && material.Attributes.GetInt( "NeedsLightProbe", 1 ) != 0 )
			material.Attributes.Set( "NeedsLightProbe", 1 );

		Host.ConfigureMaterial( material, data.Shader );
		return material;
	}
}

file sealed class ProjectedDecalLoader : ResourceLoader
{
	protected override object Load()
	{
		if ( Material.Load( Parent.Path ) is not { IsError: false } material ) return null;
		if ( material.GetTexture( "g_tColor" ) is not { } color ) return null;
		return new DecalDefinition
		{
			ColorTexture = color,
			NormalTexture = material.GetTexture( "g_tNormal" ),
			Width = 1,
			Height = 1
		};
	}
}
