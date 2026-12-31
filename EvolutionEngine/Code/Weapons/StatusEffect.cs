namespace EvolutionEngine;

/// <summary>What an element does to a character for some seconds. Every computer shows it, and the host does the damage.</summary>
public sealed class StatusEffect : Component
{
	/// <summary>Seconds between two times that it hurts.</summary>
	const float DamageInterval = 1;

	static readonly List<StatusEffect> All = [];

	GameObject _target, _attacker, _weapon;
	Element _element;
	FxPlayer _player;
	float _damage;
	TimeUntil _end, _nextDamage;

	/// <summary>Starts it, or makes it last longer when the target already has it.</summary>
	/// <param name="position">Where the target was hit.</param>
	/// <param name="damage">For each time that it hurts.</param>
	internal static void Start( GameObject target, Element element, Vector3 position, bool isRobot, float damage, GameObject attacker, GameObject weapon )
	{
		var look = ElementLook.Of( element );
		var scene = target.Scene;
		var status = All.FirstOrDefault( x => x._target == target && x._element == element );
		if ( status is null )
		{
			using var push = scene.Push();
			status = new GameObject( true, "status" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden }.AddComponent<StatusEffect>();
			(status._target, status._element, status._nextDamage) = (target, element, DamageInterval);
			All.Add( status );
			if ( look.StatusOn( isRobot ) is { } path ) status._player = FxPlayer.Attach( Characters.AnchorOf( target ), path, playSounds: true );
		}
		(status._damage, status._attacker, status._weapon, status._end) = (damage, attacker, weapon, look.Duration);

		if ( look.Burst is not null ) FxPlayer.Play( scene, look.Burst, new Transform( position ) );
		if ( !Application.IsDedicatedServer && (Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount)?.Sounds?.Find( look.Sound ) is { } sound ) Sound.Play( sound.Event, position );
	}

	protected override void OnUpdate()
	{
		if ( !Active ) return;
		if ( !_target.IsValid() || !_target.Active || _end <= 0 )
		{
			GameObject.Destroy();
			return;
		}
		if ( !Networking.IsHost || _damage <= 0 || _nextDamage > 0 ) return;
		_nextDamage = DamageInterval;
		var position = _target.GetBounds().Center;
		_target.GetComponent<IDamageable>()?.OnDamage( new DamageInfo( _damage, _attacker, _weapon ) { Position = position, Origin = position } );
	}

	protected override void OnDestroy()
	{
		All.Remove( this );
		if ( _player.IsValid() ) _player.Finish();
	}
}

/// <summary>Finds characters and their bones, both those of the game and those of the engine.</summary>
internal static class Characters
{
	/// <summary>The bones that effects name, with those of the engine's own characters.</summary>
	static readonly Dictionary<string, string> Bones = new()
	{
		["GAME_C1_HEAD1"] = "head", ["GAME_C1_NECK1"] = "neck_0", ["GAME_C1_SPINE3"] = "spine_2", ["GAME_C1_SPINE2"] = "spine_1", ["GAME_C1_SPINE1"] = "spine_0", ["GAME_C1_HIP1"] = "pelvis", ["GAME_C1_ROOT"] = "pelvis",
		["GAME_L1_ARM1"] = "arm_upper_L", ["GAME_L1_ARM2"] = "arm_lower_L", ["GAME_L1_HAND1"] = "hand_L", ["GAME_R1_ARM1"] = "arm_upper_R", ["GAME_R1_ARM2"] = "arm_lower_R", ["GAME_R1_HAND1"] = "hand_R",
		["GAME_L1_LEG1"] = "leg_upper_L", ["GAME_L1_LEG2"] = "leg_lower_L", ["GAME_L1_FOOT1"] = "ankle_L", ["GAME_R1_LEG1"] = "leg_upper_R", ["GAME_R1_LEG2"] = "leg_lower_R", ["GAME_R1_FOOT1"] = "ankle_R"
	};

	/// <summary>The object of the character that something is part of, or null.</summary>
	public static GameObject Find( GameObject part )
		=> !part.IsValid() ? null : part.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } npc ? npc.GameObject : part.GetComponentInParent<PlayerController>()?.GameObject;

	/// <summary>Null when it has no model.</summary>
	public static FxAnchor AnchorOf( GameObject character )
	{
		// What it holds is not part of it.
		var body = character.GetComponentsInChildren<SkinnedModelRenderer>().Where( x => x.GameObject.Name != "effect_body" && x.GetComponentInParent<BaseCombatWeapon>( true ) is null && x.GetComponentInParent<BaseWeaponModel>( true ) is null ).ToArray();
		var main = body.MaxBy( x => x.BoneMergeTarget.IsValid() ? -1 : x.Model?.BoneCount ?? 0 );
		return main is null ? null : new( character, FindBone, body );

		Transform? FindBone( string name )
		{
			if ( !main.IsValid() ) return null;
			if ( main.TryGetBoneTransform( name, out var place ) ) return place;
			return Bones.TryGetValue( name, out var other ) && main.TryGetBoneTransform( other, out place ) ? place : null;
		}
	}
}
