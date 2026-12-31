using System;

namespace SithEngine;

/// <summary>
/// Allows any SithEngine prop (pickups in PhysicsProp mode, crates, spinners, world weapons, backpacks)
/// to be toggled mag-sealed via Tool Gun so blaster bolts ricochet off it.
/// </summary>
[Title( "Sith Magseal" )]
[Category( "Sith Engine" )]
[Icon( "shield" )]
[Library( "sith_magseal_prop" )]
public sealed class SithMagsealProp : Component
{
	[Property, Sync, ClientEditable, Title( "Magseal" ), Group( "Prop" )]
	public bool Magseal { get; set; } = false;

	private bool _applied;
	private bool _initialized;

	protected override void OnStart()
	{
		Apply( force: true );
	}

	protected override void OnUpdate()
	{
		Apply( force: false );
	}

	private void Apply( bool force )
	{
		bool isHeldWeapon = Components.Get<SithWeapon>( FindMode.EverythingInSelf ) is { IsValid: true, IsHeld: true };
		bool active = Magseal && !isHeldWeapon;
		if ( !force && _initialized && active == _applied )
			return;

		_initialized = true;
		_applied = active;
		GameObject.Tags.Set( "magsealed", active );
	}
}
