using Sandbox;

namespace UnrealEngine2.Base;

internal static class ModelSkins
{
	/// <summary>
	/// Overrides <paramref name="renderer"/>'s material slots with a class's skins. <paramref name="convert"/> passes each
	/// through the game's model material hook (<see cref="GameMount.ModelMaterial"/>), as the model's own materials
	/// are, so a skin looks the same as a default slot, in spawn-menu icons too. <paramref name="model"/> gives the slot
	/// count when the renderer's model is only set at spawn (NPC prefabs leave it empty for the spawn menu).
	/// </summary>
	public static void Apply( ModelRenderer renderer, string mount, string[] skins, System.Func<Material, Material> convert = null, Model model = null )
	{
		if ( skins is null || (model ?? renderer.Model) is not { } target ) return;
		int count = System.Math.Min( skins.Length, target.Materials.Length );
		for ( int i = 0; i < count; i++ )
		{
			if ( skins[i] is not { } path ) continue;
			var material = Material.Load( $"mount://{mount}/{path}" );
			renderer.Materials.SetOverride( i, convert is null ? material : convert( material ) ?? material );
		}
	}
}
