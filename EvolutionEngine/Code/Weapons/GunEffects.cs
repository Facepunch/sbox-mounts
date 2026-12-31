namespace EvolutionEngine;

/// <summary>Plays the game's effects for a gun: what comes out of its muzzle and its ejection port. Every computer does this for the gun that it shows.</summary>
public sealed partial class GunEffects : Component, BaseCombatWeapon.IEvents
{
	/// <summary>The weapon's entry in Packages.bin.</summary>
	[Property] public string GamePath { get; set; }

	WeaponEffects _effects;
	BaseCombatWeapon _weapon;
	WeaponElement _element;
	readonly List<FxPlayer> _reload = [];

	/// <summary>The model that the last effect was on, as the player can change the view.</summary>
	GameObject _model;
	FxAnchor _anchor;
	bool _isFirstPerson;

	bool IsOwn => !IsProxy && GetComponentInParent<PlayerController>() is not null;

	protected override void OnStart() => Prepare();

	/// <summary>A weapon can be drawn before it has started.</summary>
	/// <returns>Whether there are effects to play.</returns>
	bool Prepare()
	{
		if ( _weapon is not null || Application.IsDedicatedServer ) return _effects is not null;
		_weapon = GetComponent<BaseCombatWeapon>( true );
		_element = GetComponent<WeaponElement>( true );
		_effects = WeaponEffects.Find( GamePath );
		// So that the first shot doesn't have to wait for it.
		_ = _effects?.Tracer;
		return _effects is not null;
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !Prepare() || weapon != _weapon ) return;
		switch ( name )
		{
			case WeaponEvents.Attack:
				Play( _effects.Shot, null );
				if ( _element.IsValid() && _effects.FlashOf( ElementLook.Of( _element.Element )?.Type ) is { } flash ) Play( [flash], null );
				if ( _effects.Projectile is not null ) _element?.Launched();
				break;
			case WeaponEvents.Reload:
				StopReload();
				Play( _effects.Reload, _reload );
				break;
			case WeaponEvents.ReloadCancel or WeaponEvents.Holster:
				StopReload();
				break;
		}
	}

	protected override void OnDisabled()
	{
		StopReload();
		StopLaser();
	}

	void StopReload()
	{
		foreach ( var effect in _reload )
			if ( effect.IsValid() ) effect.Finish();
		_reload.Clear();
	}

	void Play( WeaponEffect[] effects, List<FxPlayer> players )
	{
		if ( effects.Length == 0 || FindModel() is not { } shown ) return;
		bool own = IsOwn;
		foreach ( var effect in effects )
		{
			if ( !effect.Shows( own ) ) continue;
			var place = effect.Place;
			// These models have no bones. Except for the root, the only ones with effects are where a round leaves the gun.
			if ( effect.Bone is not (null or "GAME_C1_ROOT") ) place = shown.MuzzleGameObject.LocalTransform.ToWorld( place );
			var player = FxPlayer.Attach( _anchor, effect.Path, null, place, null, effect.Scale, _isFirstPerson );
			if ( player is not null ) players?.Add( player );
		}
	}

	/// <summary>The gun that this player sees, or null.</summary>
	BaseWeaponModel FindModel()
	{
		if ( _weapon.WeaponModel is not { } shown || !shown.IsValid() || !shown.MuzzleGameObject.IsValid() ) return null;
		// The points of the gun are on the model that has the game's own space.
		var model = shown.MuzzleGameObject.Parent;
		if ( _model != model )
		{
			_model = model;
			_anchor = new( model );
			_isFirstPerson = IsIn( model, _weapon.ViewModel );
		}
		return shown;
	}

	static bool IsIn( GameObject child, GameObject parent )
	{
		if ( !parent.IsValid() ) return false;
		for ( ; child.IsValid(); child = child.Parent )
			if ( child == parent ) return true;
		return false;
	}
}
