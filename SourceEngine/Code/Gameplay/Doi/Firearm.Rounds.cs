using System;

namespace Source1.Doi;

public partial class Firearm
{
	// The animation event, besides AE_WPN_RELOAD_OFFSCREEN, at which a reload puts its rounds in the weapon.
	const int LoadEvent = 46;

	// The rounds to draw in place of the magazine's count, while a reload's animation is ahead of or behind it.
	int? _shown;
	bool _casesDumped;

	/// <summary>
	/// A viewmodel draws the rounds that can be seen, in a magazine, belt, clip or cylinder, as the choices of a bodygroup: none first,
	/// then one more round each. A reload swaps them for the incoming ones while they are out of sight, as its animation says.
	/// </summary>
	internal override void OnViewModelSequenceEvent( ViewModel model, SourceModelSequenceData.Event animationEvent )
	{
		EjectFromEvent( model, animationEvent );
		if ( !IsReloading ) return;
		if ( animationEvent.Name == "AE_CL_CREATE_PARTICLE_BRASS" ) _casesDumped = true;
		if ( animationEvent.Name != "AE_WPN_RELOAD_OFFSCREEN" && animationEvent.Id != LoadEvent ) return;
		// A single round is counted as its insert starts, and drawn once the animation has it in.
		_shown = IncrementalReloading ? null : Math.Min( Clip1 + Ammo1, ReloadFillTarget );
	}

	protected override void OnReloadInserted()
	{
		// The Ithaca's opening from empty chambers a round by itself, so there is one insert fewer than rounds. Each round counted
		// starts the next one's insert, and the last counted has none to start.
		if ( _chamberingFromEmpty && (Clip1 >= ReloadFillTarget || Ammo1 == 0) ) return;
		if ( IncrementalReloading ) _shown = Clip1 - 1;
		base.OnReloadInserted();
	}

	protected override void OnViewModelPlaced( ViewModel model )
	{
		PlaceAim( model );
		if ( !IsReloading )
		{
			_shown = null;
			_casesDumped = false;
		}
		if ( !UsesPrimaryClip || Clip1 < 0 || model.Renderer is not { } renderer || !renderer.Model.IsValid() ) return;

		var rounds = Math.Max( _shown ?? Clip1, 0 );
		var belt = renderer.Model.Parts.Get( "Belt" );
		var shells = renderer.Model.Parts.Get( "shells" );
		if ( belt is not null ) Show( renderer, belt, rounds );
		// The Webley's "shells" are its rounds. The S&W 1917 has both, and there they are the cases of the rounds already fired.
		if ( shells is not null ) Show( renderer, shells, belt is null ? rounds : _casesDumped ? 0 : Math.Max( PrimaryClipSize - rounds, 0 ) );
	}

	static void Show( SkinnedModelRenderer renderer, Model.BodyPart part, int rounds ) =>
		renderer.SetBodyGroup( part.Name, Math.Min( rounds, part.Choices.Count - 1 ) );
}
