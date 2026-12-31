using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The game's effects for swings, hits and slams.</summary>
partial class WarframeMelee
{
	/// <summary>How much earlier than its hits a swing is visible, as a fraction of the clip.</summary>
	const float SwingLead = 0.04f;

	/// <summary>Of the swing that is going on, which end with it.</summary>
	readonly List<FxPlayer> _swingEffects = [];
	/// <summary>For as long as the weapon is in the hand.</summary>
	readonly List<FxPlayer> _heldEffects = [];
	FxPlayer _thrust;
	WeaponEffects _effects;
	int _shownSwing = -1;

	WeaponEffects Effects
	{
		get
		{
			if ( _effects is null && !Application.IsDedicatedServer ) _effects = WeaponEffects.Find( GamePath );
			return _effects;
		}
	}

	/// <summary>The game's name for the damage of the element that the player chose, or null.</summary>
	string ElementType => ElementLook.Of( GetComponent<WeaponElement>()?.Element ?? Element.None )?.Type;

	bool HasTrails => Effects?.Trails.Length > 0;

	GameObject RightWeapon => WorldModel.IsValid() ? WorldModel.GetComponentInChildren<BaseWeaponModel>( true )?.Renderer?.GameObject : null;

	/// <summary>Where the game's bones are that effects name: those of the weapon itself, and those of the character that hold it.</summary>
	FxAnchor AnchorOn( GameObject root, GameObject weapon )
	{
		var skinned = weapon.GetComponent<SkinnedModelRenderer>();
		return new( root, bone => bone switch
		{
			null => null,
			"GAME_R1_WEAPON1" => RightWeapon is { } right && right.IsValid() ? right.WorldTransform : null,
			"GAME_L1_WEAPON1" => _offHand.IsValid() ? _offHand.WorldTransform : null,
			_ => skinned.IsValid() && skinned.TryGetBoneTransform( bone, out var place ) ? place : null
		} );
	}

	static void Attach( FxAnchor anchor, WeaponEffect effect, List<FxPlayer> players )
	{
		if ( FxPlayer.Attach( anchor, effect.Path, anchor.Bone( effect.Bone ) is null ? null : effect.Bone, effect.Place, null, effect.Scale ) is { } player ) players.Add( player );
	}

	static void Finish( List<FxPlayer> players )
	{
		foreach ( var player in players )
			if ( player.IsValid() ) player.Finish();
		players.Clear();
	}

	void ShowHeld()
	{
		if ( Effects is not { Held.Length: > 0 } effects || RightWeapon is not { } weapon || !weapon.IsValid() ) return;
		var anchor = AnchorOn( weapon, weapon );
		foreach ( var effect in effects.Held ) Attach( anchor, effect, _heldEffects );
	}

	/// <summary>Follows the attack, as every swing of it has its own trails.</summary>
	void ShowSwing()
	{
		int swing = -1;
		if ( _phase == Phase.Strike )
			for ( int i = 0; i < _attack.Sweeps.Length; i++ )
				if ( _progress >= _attack.Sweeps[i].Start - SwingLead && _progress <= _attack.Sweeps[i].End ) swing = i;
		if ( swing == _shownSwing ) return;
		_shownSwing = swing;
		Finish( _swingEffects );
		// Kicks have none.
		if ( swing < 0 || _attack.Sweeps[swing].Limb is not (0 or 1) || Effects is not { } effects ) return;
		bool left = _attack.Sweeps[swing].Limb == 1;
		if ( (left && HasOffHand ? _offHand : RightWeapon) is not { } weapon || !weapon.IsValid() ) return;
		var anchor = AnchorOn( weapon, weapon );
		foreach ( var trail in left && effects.LeftTrails.Length > 0 ? effects.LeftTrails : effects.Trails ) Attach( anchor, trail, _swingEffects );
		var (elementTrail, elementSwing, _) = effects.MeleeOf( ElementType );
		// These lie over the weapon's own, which know where the blade is.
		if ( elementTrail is not null )
			foreach ( var trail in effects.Trails ) Attach( anchor, trail with { Path = elementTrail }, _swingEffects );
		if ( elementSwing is not null ) Attach( anchor, new( elementSwing, null, global::Transform.Zero ), _swingEffects );
		if ( effects.Swing is { } path ) Attach( anchor, new( path, null, global::Transform.Zero ), _swingEffects );
	}

	/// <summary>Clips say when a weapon thrusts, and when a heavy attack charges or lands.</summary>
	void ShowEvents( TimedEvent[] events, float before )
	{
		if ( Effects is not { } effects || RightWeapon is not { } weapon || !weapon.IsValid() ) return;
		foreach ( var (time, name, _) in events )
		{
			if ( time < before || time >= _progress ) continue;
			if ( name == "StartMeleeThrust" && effects.Thrust is not null )
			{
				StopThrust();
				_thrust = FxPlayer.Attach( AnchorOn( weapon, weapon ), effects.Thrust );
			}
			else if ( name == "EndMeleeThrust" ) StopThrust();
			// These are around the character, with some of it on the weapon.
			else if ( effects.ForEvent( name ) is { } path && HolderRenderer.IsValid() ) FxPlayer.Attach( AnchorOn( HolderRenderer.GameObject, weapon ), path );
		}
	}

	void StopThrust()
	{
		if ( _thrust.IsValid() ) _thrust.Finish();
		_thrust = null;
	}

	void StopEffects()
	{
		_shownSwing = -1;
		StopThrust();
		Finish( _swingEffects );
	}

	/// <returns>Whether the game has an effect for this hit.</returns>
	bool ShowGameHit( in ShotEffect shot )
	{
		if ( Characters.Find( shot.HitObject ) is not null && Effects?.MeleeOf( ElementType ).Hit is { } element ) FxPlayer.Play( Scene, element, new Transform( shot.HitPosition, Rotation.LookAt( shot.Normal ) ) );
		if ( Effects?.HitOn( WeaponEffects.MaterialOf( shot.Surface, shot.HitObject ) ).Impact != true ) return false;
		FxPlayer.Hit( Scene, _effects.Hit, shot.HitPosition, shot.Normal, shot.Surface, shot.HitObject );
		return true;
	}

	/// <returns>Whether the game has an effect for this slam.</returns>
	bool ShowGameSlam( Vector3 position, bool heavy )
	{
		if ( (heavy ? Effects?.HeavySlam : Effects?.Slam) is not { } slam ) return false;
		var ground = new Transform( position, Holder?.GameObject is { } holder && holder.IsValid() ? Rotation.FromYaw( holder.WorldRotation.Yaw() ) : Rotation.Identity );
		return FxPlayer.Play( Scene, slam.Path, ground.ToWorld( slam.Place ), scale: slam.Scale ) is not null;
	}
}
