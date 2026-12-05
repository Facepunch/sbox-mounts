using System;

namespace Source1.Doi;

/// <summary>A bayonet or knife. Day of Infamy's viewmodels have only the swings of a hit, so a swing at nothing plays one of those too.</summary>
public sealed class Melee : MeleeWeapon
{
	string _swing;

	// A hit has already picked its swing from the same ones; only a miss gets here.
	internal override string SelectAttackClip( WeaponClips clips )
	{
		if ( WeaponModel is not ViewModel { Renderer.Model: { } model } ) return null;
		var swings = ModelSequences.Of( model ).All
			.Where( x => !x.Delta && x.Activity == "ACT_VM_HITCENTER" && model.AnimationClips().ContainsKey( x.Name ) ).ToArray();
		return swings.Length > 0 ? _swing = ModelSequences.Pick( swings, Random.Shared, _swing ) : null;
	}
}
