namespace CrazyTaxi;

/// <summary>A sign whose lights go on and off, simpler from far off (FUN_004E5C50). Everyone sees their own.</summary>
public sealed class CrazyTaxiSign : Component, Component.ExecuteInEditor
{
	[Property] public ModelRenderer Near { get; set; }
	[Property] public ModelRenderer NearLights { get; set; }
	[Property] public ModelRenderer Distant { get; set; }
	[Property] public ModelRenderer DistantLights { get; set; }
	/// <summary>From here on it's the distant one, and from there on it isn't drawn.</summary>
	[Property] public float Change { get; set; }
	[Property] public float Limit { get; set; }

	Vector3? _editor;

	protected override void DrawGizmos()
	{
		if ( Scene.IsEditor ) _editor = Gizmo.Camera.Position;
	}

	protected override void OnUpdate()
	{
		if ( (Scene.IsEditor ? _editor : Scene.Camera?.WorldPosition) is not { } eye ) return;
		float far = eye.Distance( WorldPosition );
		// The count runs to 51 before it changes
		bool lit = (int)(Time.Now * 60 / 51) % 2 == 1;
		Show( Near, far <= Change );
		Show( NearLights, far <= Change && lit );
		Show( Distant, far > Change && far < Limit );
		Show( DistantLights, far > Change && far < Limit && lit );
	}

	static void Show( ModelRenderer part, bool on )
	{
		if ( part.IsValid() && part.Enabled != on ) part.Enabled = on;
	}
}
