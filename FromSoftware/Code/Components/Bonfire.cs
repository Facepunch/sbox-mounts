using System;

namespace FromSoftware;

/// <summary>The fire of a bonfire. It is only for show: nobody can rest at it.</summary>
[Title( "Bonfire" ), Category( "Dark Souls: Remastered" )]
public sealed class Bonfire : Component
{
	/// <summary>What the game calls the ashes with the sword.</summary>
	internal const string Source = "obj/o0200";

	/// <summary>How far the fire is above the ground, on top of the ashes.</summary>
	const float Height = 7;

	const float LightHeight = 10, LightRadius = 150;
	static readonly Color LightColor = new Color( 1, 0.36f, 0.1f ) * 0.7f;

	/// <summary>The game's own fire, effect 90001.</summary>
	static readonly FlameLayer[] layers =
	[
		new( "s61617", 8, 8, 1, 5, 2, new( 0.4f, 0.2f ), new( 1, 0.5f ), new( 1, 2.5f ), 3, 1.2f, 0, 4, false ),
		new( "s20030", 8, 5, 2, 2, 2, new( 0.125f, 0.25f ), 1, new( 2.5f, 3.75f ), 0.5f, 3.9f, 3.9f, 2, false ),
		new( "s20030", 8, 5, 2, 6, 1, new( 0.0625f, 0.125f ), 1, 3.75f, 4, 3.9f, 3.9f, 2, true ),
		new( "s20016", 8, 4, 0, 12, 2, 0.025f, 1, 0.25f, 3, 9.8f, 9.8f, 5, true ),
		new( "s01036", 1, 1, 0, 1, 2, 1.25f, 1, 1, 0, 0, 0, 0.12f, false )
	];

	PointLight _light;
	GameObject _fire;

	/// <summary>Everyone makes the fire for themselves, so that nothing of it is sent or saved.</summary>
	protected override void OnEnabled()
	{
		_fire = new GameObject( GameObject, true, "fire" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved, LocalPosition = Vector3.Up * Height };
		foreach ( var layer in layers ) layer.AddTo( _fire );

		_light = new GameObject( _fire, true, "light" ) { LocalPosition = Vector3.Up * LightHeight }.AddComponent<PointLight>();
		(_light.Radius, _light.LightColor, _light.Shadows) = (LightRadius, LightColor, false);
	}

	protected override void OnDisabled()
	{
		_fire?.Destroy();
		_fire = null;
	}

	protected override void OnUpdate()
	{
		if ( _light.IsValid() ) _light.LightColor = LightColor * (1 + 0.12f * MathF.Sin( Time.Now * 11 ) + 0.08f * MathF.Sin( Time.Now * 23.7f ));
	}
}
