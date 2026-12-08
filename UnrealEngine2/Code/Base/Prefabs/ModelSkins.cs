using Sandbox;

namespace UnrealEngine2.Base;

internal static class ModelSkins
{
	public static void Apply( ModelRenderer renderer, string mount, string[] skins )
	{
		if ( skins is null ) return;
		int count = System.Math.Min( skins.Length, renderer.Model.Materials.Length );
		for ( int i = 0; i < count; i++ )
			if ( skins[i] is { } path ) renderer.Materials.SetOverride( i, Material.Load( $"mount://{mount}/{path}" ) );
	}
}
