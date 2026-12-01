namespace Source1.JabroniBrawl;

static class ProjectileTrail
{
	internal static TrailRenderer Attach( GameObject visual, string mount, Color tint, float startWidth, float endWidth, float life,
		string material = "sprites/trail_white_sprite", float unitsPerTexture = 500, float pointDistance = 3 )
	{
		if ( MountedEffects.BeamTexture( material, mount ) is not { } texture ) return null;
		var trail = visual.AddComponent<TrailRenderer>();
		trail.Texturing = texture with { WorldSpace = true, UnitsPerTexture = unitsPerTexture };
		trail.Face = SceneLineObject.FaceMode.Camera;
		trail.Opaque = false;
		trail.Color = Gradient.FromColors( tint, tint.WithAlpha( 0 ) );
		trail.Width = new Curve( new Curve.Frame( 0, startWidth ) { Mode = Curve.HandleMode.Linear }, new Curve.Frame( 1, endWidth ) );
		trail.LifeTime = life;
		trail.PointDistance = pointDistance;
		trail.MaxPoints = 128;
		return trail;
	}
}
