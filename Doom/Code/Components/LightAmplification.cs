namespace Doom;

public sealed class LightAmplification : TimedPowerup
{
	internal const string Attribute = "SectorFullbright";
	private bool active;

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || IsProxy ) return;

		int tics = (int)(Remaining * 35);
		bool visible = tics > 128 || (tics > 0 && (tics & 8) != 0);
		var immunity = GetComponent<Invulnerability>();
		SetActive( visible && (!immunity.IsValid() || immunity.Remaining <= 0) );
	}

	protected override void OnDisabled() => SetActive( false );

	private void SetActive( bool enabled )
	{
		if ( active == enabled ) return;
		active = enabled;
		Scene.RenderAttributes.Set( Attribute, enabled );
		foreach ( var sprite in Scene.GetAllComponents<SectorTint>() ) sprite.Apply( enabled );
	}
}

public sealed class SectorTint : Component
{
	[RequireComponent] public SpriteRenderer Renderer { get; set; }
	[Property] public Color Color { get; set; }

	internal static void Set( SpriteRenderer renderer, Color color )
	{
		var tint = renderer.GameObject.GetOrAddComponent<SectorTint>();
		tint.Color = color;
		renderer.Color = color;
	}

	internal static void Copy( SpriteRenderer from, SpriteRenderer to )
	{
		if ( from.GetComponent<SectorTint>() is { } tint ) Set( to, tint.Color );
		else to.Color = from.Color;
	}

	protected override void OnStart() => Apply( Scene.RenderAttributes.GetBool( LightAmplification.Attribute ) );

	internal void Apply( bool fullbright )
	{
		if ( Renderer.IsValid() && Renderer.Lighting ) Renderer.Color = fullbright ? Color.White : Color;
	}
}
