using Sandbox.Movement;
using static Source1.MovementTrigger;

namespace Source1;

[Hide]
public sealed class MovementRestrictions : Component
{
	readonly Dictionary<Component, Restrictions> _sources = [];
	bool _forcedDuck;
	Restrictions _active;
	MoveModeWalk _walk;
	float _step;
	System.IDisposable _input;

	internal void SetRestriction( Component source, Restrictions settings )
	{
		if ( settings == 0 ) _sources.Remove( source );
		else _sources[source] = settings;

		_active = 0;
		foreach ( var settingsValue in _sources.Values ) _active |= settingsValue;

		if ( _forcedDuck || (_active & (Restrictions.Duck | Restrictions.Walk | Restrictions.NoJump)) != 0 )
			_input ??= Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, ApplyInput, nameof( MovementRestrictions ), "Apply movement trigger input" );
		else ReleaseInput();

		if ( (_active & Restrictions.NoStep) == 0 ) RestoreStep();
		else if ( !_walk.IsValid() && GetComponent<MoveModeWalk>() is { } walk )
		{
			_walk = walk;
			_step = walk.StepUpHeight;
			walk.StepUpHeight = 0;
		}
	}

	void ApplyInput()
	{
		if ( GetComponent<PlayerController>() is not { IsProxy: false } player ) return;
		if ( !player.UseInputControls )
		{
			// Controllers with custom movement have no input action to hold.
			// Only undo our own crouch, retrying until the hull has headroom.
			var duck = (_active & Restrictions.Duck) != 0;
			if ( duck && !player.IsDucking ) _forcedDuck = true;
			if ( _forcedDuck )
			{
				player.UpdateDucking( duck );
				_forcedDuck = player.IsDucking;
			}
			if ( !_forcedDuck && _active == 0 ) ReleaseInput();
			return;
		}
		_forcedDuck = false;
		if ( _active == 0 ) { ReleaseInput(); return; }
		if ( (_active & Restrictions.NoJump) != 0 ) Input.Clear( "jump" );
		if ( (_active & Restrictions.Duck) != 0 && !string.IsNullOrWhiteSpace( player.DuckButton ) ) Input.SetAction( player.DuckButton, true );
		if ( (_active & Restrictions.Walk) != 0 && !string.IsNullOrWhiteSpace( player.AltMoveButton ) ) Input.SetAction( player.AltMoveButton, player.RunByDefault );
	}

	void RestoreStep()
	{
		if ( _walk.IsValid() ) _walk.StepUpHeight = _step;
		_walk = null;
	}

	void ReleaseInput()
	{
		_input?.Dispose();
		_input = null;
	}

	protected override void OnDestroy()
	{
		ReleaseInput();
		RestoreStep();
	}
}
