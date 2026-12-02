namespace Source1;

/// <summary>Projects the static cable path into the world coordinates consumed by LineRenderer.</summary>
[Title( "Source Map Cable" )]
[Category( "Source 1" )]
public sealed class SourceMapCable : Component, Component.ExecuteInEditor
{
	[Property] public List<Vector3> LocalPoints { get; set; }
	private Transform? lastTransform;
	private LineRenderer line;

	protected override void OnEnabled()
	{
		line = GetComponent<LineRenderer>();
		lastTransform = null;
		UpdatePoints();
	}

	protected override void OnUpdate() => UpdatePoints();

	private void UpdatePoints()
	{
		var transform = WorldTransform;
		if ( !line.IsValid() || LocalPoints is null || lastTransform == transform ) return;
		line.VectorPoints = LocalPoints.Select( point => transform.PointToWorld( point ) ).ToList();
		lastTransform = transform;
	}
}
