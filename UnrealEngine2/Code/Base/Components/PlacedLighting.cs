using Sandbox;

namespace UnrealEngine2.Base;

public sealed class PlacedLighting : Component, Component.ExecuteInEditor
{
	[Property] public Texture Atlas { get; set; }
	[Property] public int Offset { get; set; }

	[Property] public Vector3 ZoneAmbient { get; set; }

	protected override void OnEnabled()
	{
		var attributes = GetComponent<ModelRenderer>().Attributes;
		attributes.Set( "g_tPlacedLighting", Atlas );
		attributes.Set( "g_nLightOffset", Offset );
		attributes.Set( "g_vZoneAmbient", ZoneAmbient );
	}
}
