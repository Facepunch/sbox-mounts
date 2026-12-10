import sbox.surface.v1;

public struct BlackUnlit : ISurface
{
	bool FogEnabled = true;

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		o.Unlit = true;
		o.Albedo = 0;
		o.Fog = FogEnabled;
	}
}
