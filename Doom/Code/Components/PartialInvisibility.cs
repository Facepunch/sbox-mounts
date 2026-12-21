namespace Doom;

public sealed class PartialInvisibility : TimedPowerup
{

	private readonly Dictionary<ModelRenderer, Color> originalTints = [];
	internal bool DrawFuzz => Remaining > 0 && (Remaining > 128f / 35 || ((int)(Remaining * 35) & 8) != 0);
	internal static Color FuzzTint( Color original ) => Color.Black.WithAlpha( original.a * 0.35f );

	protected override void OnPreRender()
	{
		if ( !DrawFuzz || GetComponent<PlayerController>()?.Renderer is not { IsValid: true } body )
		{
			RestoreTints();
			return;
		}

		foreach ( var (renderer, tint) in originalTints )
		{
			if ( renderer.IsValid() && renderer.GameObject.IsAncestor( body.GameObject ) ) continue;
			Restore( renderer, tint );
			originalTints.Remove( renderer );
		}
		foreach ( var renderer in body.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( originalTints.TryGetValue( renderer, out var tint ) && renderer.Tint == FuzzTint( tint ) ) continue;
			originalTints[renderer] = renderer.Tint;
			renderer.Tint = FuzzTint( renderer.Tint );
		}
	}

	protected override void OnDisabled() => RestoreTints();

	private void RestoreTints()
	{
		foreach ( var (renderer, tint) in originalTints ) Restore( renderer, tint );
		originalTints.Clear();
	}

	private static void Restore( ModelRenderer renderer, Color tint )
	{
		if ( renderer.IsValid() && renderer.Tint == FuzzTint( tint ) ) renderer.Tint = tint;
	}

	internal static Vector3 Scatter( GameObject target, Vector3 direction, float angleStep )
	{
		if ( !target.IsValid() ) return direction;
		var power = target.GetComponent<PartialInvisibility>();
		if ( !(power.IsValid() && power.Remaining > 0) && !target.GetComponent<Spectre>().IsValid() )
			return direction;

		float yaw = (Game.Random.Int( 0, 255 ) - Game.Random.Int( 0, 255 )) * angleStep;
		return Rotation.FromYaw( yaw ) * direction;
	}
}
