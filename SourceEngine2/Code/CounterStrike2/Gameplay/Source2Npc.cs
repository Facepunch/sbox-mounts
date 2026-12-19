using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2Npc : BaseCombatNpc
{
	[Property] public string Clips { get; set; }

	[Property, Title( "#entity.property.npc_friendly" ), Description( "#entity.description.npc_friendly" ), ClientEditable]
	public bool Friendly
	{
		get => Faction == Factions.Ally;
		set
		{
			if ( value != Friendly )
				Faction = value ? Factions.Ally : Factions.Enemy;
		}
	}

	[Property] public float WalkSpeed { get; set; }
	[Property] public float RunSpeed { get; set; }

	private static readonly string[] Directions = ["n", "nw", "w", "sw", "s", "se", "e", "ne"];

	private Clip clip;
	private string playing;
	private Clip stance;
	private string standing;
	private Clip shoot;
	private Clip reload;
	private TimeSince reloading;
	private bool wasReloading;
	private float phase;
	private bool moving;
	private Vector3 velocity;
	private Vector3? previous;
	private Transform[] locals;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || Renderer.Model is null || !Renderer.SceneModel.IsValid() )
			return;

		if ( Time.Delta > 0 )
		{
			var moved = (WorldPosition - (previous ?? WorldPosition)).WithZ( 0 ) / Time.Delta;
			previous = WorldPosition;
			velocity = Vector3.Lerp( velocity, moved.Length < RunSpeed * 3 ? moved : velocity, MathF.Min( Time.Delta * 8, 1 ) );
		}

		var speed = velocity.Length;
		moving = speed > (moving ? 15 : 35);
		var hold = Weapon?.HoldType == "pistol" ? "pistol" : "rifle";
		var path = (Weapon as Source2Weapon)?.NpcIdle ?? $"{Clips}/{hold}/_default_{hold}/idle_{hold}.anim";
		var rate = 1f;

		if ( standing != path )
		{
			standing = path;
			stance = Clip.Load( path );
			var gun = Weapon as Source2Weapon;
			shoot = gun?.NpcShoot is { } fire ? Clip.Load( fire ) : null;
			reload = gun?.NpcReload is { } load ? Clip.Load( load ) : null;
		}

		if ( moving )
		{
			var local = Renderer.WorldRotation.Inverse * velocity;
			var direction = Directions[((int)MathF.Round( MathF.Atan2( local.y, local.x ) / (MathF.PI / 4) ) + 8) % 8];
			var walking = speed < (WalkSpeed + RunSpeed) / 2;
			path = $"{Clips}/{hold}/_default_{hold}/{(walking ? "walk" : "run")}_{direction}_{hold}.anim";
			rate = speed / (walking ? WalkSpeed : RunSpeed);
		}

		if ( playing != path )
		{
			playing = path;
			clip = Clip.Load( path );
		}

		if ( clip is { IsError: false, Duration: > 0 } )
		{
			phase = (phase + Time.Delta * rate / clip.Duration) % 1;
			Pose( phase );
		}

		StandOnGround();
		AttachWeapon();
	}

	private static Transform ModelSpace( Clip source, float time, string name )
	{
		var bones = source.Skeleton.Bones;
		var result = global::Transform.Zero;
		for ( var bone = bones.FirstOrDefault( x => x.Name == name ); bone is not null; bone = bone.ParentIndex < 0 ? null : bones[bone.ParentIndex] )
			result = source.GetLocalTransform( time, bone.Index ).ToWorld( result );
		return result;
	}

	private (Clip Clip, float Time) Action()
	{
		var gun = Weapon as Source2Weapon;
		if ( gun.IsValid() && gun.IsReloading != wasReloading )
		{
			wasReloading = gun.IsReloading;
			reloading = 0;
		}

		if ( gun.IsValid() && gun.IsReloading && reload is { IsError: false, Duration: > 0 } )
			return (reload, gun.IncrementalReloading ? reloading / reload.Duration % 1 : MathF.Min( reloading / gun.ReloadTime, 1 ));

		if ( gun.IsValid() && shoot is { IsError: false, Duration: > 0 } && gun.Shot < shoot.Duration )
			return (shoot, gun.Shot / shoot.Duration);

		return (stance, 0);
	}

	private float AimPitch()
	{
		if ( !Weapon.IsValid() )
			return 0;

		var aim = Weapon.AimRay.Forward;
		if ( aim.AlmostEqual( Weapon.GetMuzzleTransform().Rotation.Forward, 0.00001f ) )
			return 0;

		var direction = Renderer.WorldRotation.Inverse * aim;
		return Math.Clamp( Rotation.LookAt( direction ).Pitch(), -50, 50 );
	}

	private void Pose( float time )
	{
		var rig = clip.Skeleton.Bones.ToDictionary( x => x.Name, x => x.Index );
		var bones = Renderer.Model.Bones.AllBones;
		var pose = new Transform[bones.Count];
		var blend = locals is null ? 1 : MathF.Min( Time.Delta * 15, 1 );
		locals ??= new Transform[bones.Count];
		var aim = stance is { IsError: false };
		var (action, at) = aim ? Action() : default;
		var chest = aim ? ModelSpace( action, at, "spine_0" ) : default;
		var pitch = Rotation.FromPitch( AimPitch() );
		var held = aim ? action.Skeleton.Bones.ToDictionary( x => x.Name, x => x.Index ) : rig;
		var sway = aim ? ModelSpace( clip, time, "spine_0" ).Rotation * ModelSpace( clip, 0, "spine_0" ).Rotation.Inverse : default;
		var upper = new bool[bones.Count];
		foreach ( var bone in bones )
		{
			var torso = aim && bone.Name == "spine_0";
			upper[bone.Index] = torso || bone.Parent is not null && upper[bone.Parent.Index];
			var source = upper[bone.Index] ? action : clip;
			var local = bone.Name == "root_motion" ? global::Transform.Zero
				: (upper[bone.Index] ? held : rig).TryGetValue( bone.Name, out var index ) ? source.GetLocalTransform( upper[bone.Index] ? at : time, index )
				: bone.Parent is null ? bone.LocalTransform : bone.Parent.LocalTransform.ToLocal( bone.LocalTransform );
			if ( torso )
			{
				var parent = pose[bone.Parent.Index];
				local = parent.ToLocal( new Transform( parent.ToWorld( local ).Position, pitch * sway * chest.Rotation ) );
			}

			local = locals[bone.Index] = global::Transform.Lerp( locals[bone.Index], local, blend, true );
			pose[bone.Index] = bone.Parent is null ? local : pose[bone.Parent.Index].ToWorld( local );
			Renderer.SetBoneTransform( bone, pose[bone.Index] );
		}

		if ( aim && Renderer.Model.Bones.GetBone( "spine_0" ) is { } spine && Renderer.Model.Bones.GetBone( "wpn" ) is { } grip )
			Renderer.SetBoneTransform( grip, pose[spine.Index].ToWorld( chest.ToLocal( ModelSpace( action, at, "wpn" ) ) ) );
	}

	private void StandOnGround()
	{
		var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16, WorldPosition + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "trigger" )
			.Run();
		var height = floor.Hit ? floor.HitPosition.z - WorldPosition.z : 0;
		Renderer.GameObject.LocalPosition = Vector3.Up * height;
	}

	private void AttachWeapon()
	{
		var held = Weapon?.WorldModel;
		if ( !held.IsValid() || Renderer.GetBoneObject( "wpn" ) is not { } hand || held.Parent == hand )
			return;

		held.Parent = hand;
		held.LocalTransform = global::Transform.Zero;
	}
}
