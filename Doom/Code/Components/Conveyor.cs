namespace Doom;

public sealed class Conveyor : Component
{
	public enum Effect { AccelerateCarry, Scroll, Carry, ScrollAndCarry }
	public sealed record Source( GameObject Floor, GameObject Ceiling, float RestHeight, Vector2 Direction, Effect Mode );
	[Property] public Source[] Sources { get; set; } = [];
	[Property] public Vector3 BaseVelocity { get; set; }
	[Property] public float TextureRepeat { get; set; }
	private Collider belt;
	private Renderer[] renderers = [];
	private Vector2? previousTravel;
	private Vector2 previousOffset;

	protected override void OnStart()
	{
		belt = GetComponent<Collider>();
		if ( !Application.IsHeadless ) renderers = GetComponents<Renderer>().ToArray();
	}

	protected override void OnFixedUpdate()
	{
		if ( !belt.IsValid() ) return;
		var velocity = BaseVelocity;
		var offset = Vector2.Zero;
		var carried = Vector2.Zero;
		foreach ( var source in Sources )
		{
			if ( source is null || !source.Floor.IsValid() || !source.Ceiling.IsValid() ) continue;
			float travel = source.Floor.LocalPosition.z + source.Ceiling.LocalPosition.z - source.RestHeight;
			var distance = source.Direction * travel;
			if ( source.Mode is Effect.Scroll or Effect.ScrollAndCarry ) offset += distance;
			if ( source.Mode is Effect.Carry or Effect.ScrollAndCarry ) carried += distance;
			else if ( source.Mode == Effect.AccelerateCarry ) velocity += new Vector3( distance.x, distance.y, 0 ) * MovableSector.TicRate;
		}
		if ( previousTravel is { } last && Time.Delta > 0 )
			velocity += new Vector3( carried.x - last.x, carried.y - last.y, 0 ) / Time.Delta;
		previousTravel = carried;
		if ( previousOffset != offset )
		{
			if ( TextureRepeat > 0 )
				foreach ( var renderer in renderers )
					if ( renderer.IsValid() ) renderer.Attributes.Set( "FloorScrollOffset", new Vector2( -offset.x, offset.y ) / TextureRepeat );
			previousOffset = offset;
		}
		if ( belt.SurfaceVelocity != velocity ) belt.SurfaceVelocity = velocity;
	}
}
