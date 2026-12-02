namespace Source1;

/// <summary>Projects the irises of a mounted Source model using its eyeball definitions and authored gaze controls.</summary>
[Category( "Source 1" )]
public sealed class SourceEyePose : Component, Component.ExecuteInEditor
{
	[Property] public float Pitch { get; set; }
	[Property] public float Yaw { get; set; }
	[Property] public bool UseWorldTarget { get; set; }
	[Property] public Vector3 WorldTarget { get; set; }
	/// <summary>Gaze target relative to the eyes attachment, including the distance at which both eyes converge.</summary>
	[Property] public Vector3 LocalTarget { get; set; } = Vector3.Forward * 128;

	Model _model;
	SkinnedModelRenderer _renderer;
	ModelEyeProjection _projection;

	protected override void OnPreRender()
	{
		var renderer = GetComponent<SkinnedModelRenderer>();
		if ( renderer != _renderer || renderer?.Model != _model )
		{
			_projection?.Clear();
			_renderer = renderer;
			_model = renderer?.Model;
			_projection = _model?.GetData<ModelFlexRules>() is { Eyes.Length: > 0 } rules
				? new( renderer, rules ) : null;
		}
		_projection?.Update( UseWorldTarget ? WorldTarget : null, Pitch, Yaw, LocalTarget );
	}

	protected override void OnDisabled()
	{
		_projection?.Clear();
		_projection = null;
		_model = null;
		_renderer = null;
	}
}
