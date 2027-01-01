namespace Source1.Portals;

// Enlarge only the opening. Both ends share these dimensions, so the
// transform through a portal stays rigid and never scales a traveller.
internal readonly record struct PortalSize( int Scale )
{
	public const int MaxScale = 8;
	public float HalfWidth => PortalSurface.HalfWidth * Scale;
	public float HalfHeight => PortalSurface.HalfHeight * Scale;

	public BBox Bounds( float back, float front, float inset = 0 ) =>
		new( new Vector3( back, inset - HalfWidth, inset - HalfHeight ),
			new Vector3( front, HalfWidth - inset, HalfHeight - inset ) );
}
