using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
namespace SourceEngine2.CounterStrike2;

public sealed class Source2Dropped : Component
{
	[Property] public GameObject Model { get; set; }

	protected override void OnUpdate()
	{
		if ( Model.IsValid() && GetComponent<BaseCombatWeapon>() is { } weapon )
			Model.Enabled = !weapon.IsHeld;
	}
}
