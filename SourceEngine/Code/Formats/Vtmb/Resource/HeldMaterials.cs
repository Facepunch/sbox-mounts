using System;
using System.Collections.Generic;

namespace Source1.Vtmb;

/// <summary>
/// Keeps every material the mount makes in code referenced, by name. The engine holds a code-made material's values,
/// textures and features on its managed object, and finds that object again through a weak cache. A model or scene that
/// names the material but doesn't hold it gets a fresh object once the first is collected, with none of what was set, and
/// the renderer then looks for a <c>.vmat</c> file that doesn't exist and draws the error material. Making a material under
/// a name again replaces the one held under it, so this holds one material per name.
/// </summary>
internal static class HeldMaterials
{
	private static readonly Dictionary<string, Material> held = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Hold <paramref name="material"/> under its name, and return it.</summary>
	public static Material Keep( Material material )
	{
		if ( material is null || string.IsNullOrEmpty( material.Name ) )
			return material;
		lock ( held )
			held[material.Name] = material;
		return material;
	}
}
