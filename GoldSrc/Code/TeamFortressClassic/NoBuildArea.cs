namespace GoldSrc.TeamFortressClassic;

[Hide]
public sealed class NoBuildArea : GoldSrc.Maps.MapEntity
{
	[Property] public BBox Bounds { get; set; }

	// TFC checks the proposed building origin against the brush entity's axis-aligned bounds.
	internal static bool Blocks( Scene scene, Vector3 site ) => scene.GetAllComponents<NoBuildArea>()
		.Any( area => area.Bounds.Contains( area.WorldTransform.PointToLocal( site ) ) );
}
