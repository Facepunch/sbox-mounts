namespace Source1.L4d2;

public sealed class WeaponViewModel : L4d.WeaponViewModel
{
	// Retail plays the full magazine reload. Its sound events still come from the companion layer.
	protected override string ActionLayerActivity( string activity ) => activity == "ACT_VM_RELOAD" ? null : ActionLayer( activity );

	internal static string ActionLayer( string activity ) =>
		activity?.StartsWith( "ACT_VM_" ) == true && !activity.StartsWith( "ACT_VM_IDLE" ) && !activity.EndsWith( "_LAYER" ) ? activity + "_LAYER" : null;
}
