using System;

namespace EvolutionEngine;

/// <summary>What an enemy sounds and looks like. Each computer works that out for itself.</summary>
internal sealed class NpcPresence
{
	const float StepHeight = 24;

	readonly SkinnedModelRenderer _renderer;
	readonly NpcVoice _voice;
	readonly NpcMotion _motion;
	readonly NpcArms _arms;
	readonly NpcBody _body;

	/// <param name="weapon">Its entry in Packages.bin, or null.</param>
	NpcPresence( WarframeMount mount, NpcDefinition definition, SkinnedModelRenderer renderer, string avatar, string weapon )
	{
		_renderer = renderer;
		var source = new SoundSource( renderer.GameObject );
		var anchor = new FxAnchor( renderer.GameObject, PlaceOf );
		_voice = new( mount, source, avatar );
		_motion = new( mount, source, anchor, avatar, definition );
		if ( !string.IsNullOrEmpty( weapon ) ) _arms = new( mount, source, anchor, weapon, definition );
		_body = new( mount, source, anchor, avatar, definition );
	}

	/// <summary>Returns null when there is nothing to show it with.</summary>
	public static NpcPresence Create( SkinnedModelRenderer renderer, string id, string avatar, string weapon )
	{
		if ( Application.IsDedicatedServer || !renderer.IsValid() || string.IsNullOrEmpty( avatar ) ) return null;
		if ( Sandbox.Mounting.Directory.Get( "warframe" ) is not WarframeMount { Sounds: not null } mount || NpcDefinition.All.FirstOrDefault( x => x.Id == id ) is not { } definition ) return null;
		return new( mount, definition, renderer, avatar, weapon );
	}

	public void Update( bool alert, int attack, int serial )
	{
		var sequence = _renderer.Sequence;
		_motion.Update( sequence.Name, sequence.TimeNormalized, serial, FindGround );
		_arms?.Update( attack, serial, attack >= 0 && sequence.Name == $"attack{attack}" ? sequence.TimeNormalized : 0 );
		_voice.Update( alert );
		_body.Update();
	}

	/// <summary>For the body that stays behind.</summary>
	public void UpdateDead() => _motion.Update( _renderer.Sequence.Name, _renderer.Sequence.TimeNormalized, 0, FindGround );

	public void Attack() => _voice.Attack();
	public void Shoot( bool first, Vector3 to, Vector3 normal ) => _arms?.Shoot( first, to, normal );
	public void Strike( Vector3 at, Vector3 normal ) => _arms?.Strike( at, normal );

	public void Hurt( Vector3 at, Vector3 direction, float damage, bool head )
	{
		_body.Hurt( at, direction, damage, head );
		_voice.Hurt();
	}

	public void Die()
	{
		_body.Die();
		_voice.Die();
	}

	public void Vanish() => _body.Vanish();

	public void Stop()
	{
		_voice.Stop();
		_motion.Stop();
		_arms?.Stop();
		_body.Stop();
	}

	SceneTraceResult FindGround( string bone )
	{
		var root = _renderer.WorldPosition;
		var from = (bone is null ? null : PlaceOf( bone ))?.Position ?? root;
		return _renderer.Scene.Trace.Ray( from.WithZ( MathF.Max( from.z, root.z + StepHeight ) ), from.WithZ( root.z - StepHeight ) ).IgnoreGameObjectHierarchy( _renderer.GameObject.Root )
			.WithoutTags( "trigger", "player", "playercontroller", "npc", "ragdoll" ).Run();
	}

	/// <summary>Where a bone is on the screen. The enemy itself for one that it lacks.</summary>
	Transform? PlaceOf( string name )
	{
		if ( !_renderer.IsValid() ) return null;
		if ( name == MechEffects.MuzzleBone && _renderer.GetAttachment( NpcModelLoader.MuzzleAttachment ) is { } muzzle ) return muzzle;
		return _renderer.Model.Bones.GetBone( name ) is { } bone && _renderer.TryGetBoneTransformAnimation( bone, out var place ) ? place : _renderer.WorldTransform;
	}
}

partial class WarframeNpc
{
	/// <summary>The name that the mount has for it.</summary>
	[Property] public string EnemyId { get; set; }
	/// <summary>Entries in Packages.bin.</summary>
	[Property] public string AvatarPath { get; set; }
	[Property] public string WeaponPath { get; set; }

	NpcPresence _presence;
	bool _hasPresence;
	int _heardAttack;

	void ShowPresence()
	{
		if ( !_hasPresence ) (_hasPresence, _heardAttack, _presence) = (true, AttackSerial, NpcPresence.Create( Renderer, EnemyId, AvatarPath, WeaponPath ));
		if ( _presence is null || !Renderer.IsValid() ) return;
		if ( _heardAttack != AttackSerial )
		{
			_heardAttack = AttackSerial;
			_presence.Attack();
		}
		_presence.Update( IsAlert, Attack, AttackSerial );
	}

	protected override void OnDisabled()
	{
		_presence?.Stop();
		(_presence, _hasPresence) = (null, false);
		base.OnDisabled();
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowShot( bool first, Vector3 to, Vector3 normal ) => _presence?.Shoot( first, to, normal );

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowStrike( Vector3 at, Vector3 normal ) => _presence?.Strike( at, normal );

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowHurt( Vector3 at, Vector3 direction, float damage, bool head ) => _presence?.Hurt( at, direction, damage, head );
}
