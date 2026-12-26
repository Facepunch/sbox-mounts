using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Animation;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed class ViewClip
{
	[Property] public string Role { get; set; }
	[Property] public Clip Arms { get; set; }
	[Property] public Clip Gun { get; set; }
}

public sealed class ViewSound
{
	[Property] public string Role { get; set; }
	[Property] public float Time { get; set; }
	[Property] public SoundEvent Sound { get; set; }
}

public sealed class Source2ViewModel : BaseWeaponModel
{
	[Property] public SkinnedModelRenderer Gun { get; set; }
	[Property] public List<ViewClip> Clips { get; set; } = [];
	[Property] public List<ViewSound> Sounds { get; set; } = [];

	private readonly Dictionary<Clip, Graph> graphs = [];
	private ViewClip playing;
	private TimeSince started;
	private float heard;
	private bool left;
	private readonly Dictionary<string, Vector3> muzzles = [];

	private TextRenderer screen;
	private string charge;
	private readonly List<SoundHandle> pulling = [];

	internal bool Pulling => playing?.Role == "pullpin";

	internal float? Length( string role ) => Clips.FirstOrDefault( x => x.Role == role )?.Arms.Duration;

	internal void Pull( string role )
	{
		charge = role;
		Play( "pullpin", role );
	}

	private void Release()
	{
		foreach ( var sound in pulling )
			sound?.Stop();
		pulling.Clear();
		Light( false );
	}

	private void Light( bool lit )
	{
		if ( GetComponent<Source2Wick>( true ) is { } wick )
			wick.Enabled = lit;
	}

	protected override void OnDisabled() => Release();

	private BaseCombatWeapon Weapon => GetComponentInParent<BaseCombatWeapon>();

	private bool Empty => Weapon is { Clip1: 0 };

	private bool Has( string role ) => Clips.Any( x => x.Role == role );

	private string Idle => Empty && Has( "idle_empty" ) ? "idle_empty" : "idle";

	public override void OnDeploy()
	{
		Release();
		Play( "draw" );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		if ( Weapon is not (Source2Knife or Source2Grenade) )
		{
			left = Has( "fire_left" ) && (Empty || !left);
			if ( muzzles.TryGetValue( left ? "muzzle_l" : "muzzle_r", out var position ) && MuzzleGameObject.IsValid() )
				MuzzleGameObject.LocalPosition = position;
		}

		base.OnAttack( hitPoint, origin );
		if ( Weapon is Source2Knife knife )
		{
			var swing = knife.Heavy ? "heavy" : "light";
			Play( $"{swing}_{(knife.Landed ? "hit" : "miss")}", $"{swing}_miss" );
			return;
		}

		if ( Weapon is Source2Grenade )
		{
			var under = charge == "charge_low";
			Release();
			Play( under ? "fire_under" : "fire", "fire" );
			return;
		}

		Play( Empty ? "fire_empty" : left ? "fire_left" : "fire", "fire" );
	}

	public override void OnReloadStart() => Play( Empty ? "reload_empty" : "reload", "reload" );

	protected override void OnPreRender()
	{
		if ( playing is null )
			Play( "idle" );
		if ( playing is null || !Renderer.IsValid() )
			return;

		float elapsed = started;
		foreach ( var sound in Sounds )
		{
			if ( sound.Role == playing.Role && sound.Time >= heard && sound.Time < elapsed )
			{
				var handle = Sound.Play( sound.Sound, WorldPosition );
				if ( Pulling )
					pulling.Add( handle );
			}
		}
		heard = elapsed;

		var idle = playing.Role.StartsWith( "idle" );
		var held = playing.Role.StartsWith( "charge" );
		if ( idle && Has( "inspect" ) && Input.Keyboard.Pressed( "i" ) )
			Play( "inspect" );
		else if ( Pulling && elapsed >= playing.Arms.Duration )
		{
			Play( charge );
			Light( true );
		}
		else if ( idle ? playing.Role != Idle : !held && elapsed >= playing.Arms.Duration )
			Play( playing.Role.StartsWith( "fire" ) && Weapon is Source2Grenade ? "draw" : Idle );

		var time = playing.Arms.Duration > 0 ? (float)started / playing.Arms.Duration : 0;
		time = playing.Role.StartsWith( "idle" ) || playing.Role.StartsWith( "charge" ) ? time % 1 : MathF.Min( time, 1 );
		Renderer.Animation.Parameters.Set( "time", time );
		Type();
		Pose( time );
	}

	private void Type()
	{
		if ( Weapon is not Source2Grenade { Plant: true } || !Gun.IsValid() )
			return;

		if ( !screen.IsValid() )
		{
			screen = Source2Keypad.Screen( Gun.GameObject );
			screen.RenderOptions.Game = false;
			screen.RenderOptions.Overlay = true;
		}

		screen.Enabled = playing.Role == "fire";
		var presses = Sounds.Count( x => x.Role == "fire" && x.Time < (float)started && x.Sound.ResourcePath.Contains( "keypress" ) );
		screen.Text = Source2Keypad.Typed( presses );
	}

	private void Pose( float time )
	{
		if ( playing.Gun is not { } clip || !Gun.IsValid() || !Gun.SceneModel.IsValid() )
			return;

		var arms = playing.Arms.Skeleton.Bones;
		var hold = global::Transform.Zero;
		for ( var bone = arms.FirstOrDefault( x => x.Name == "wpn" ); bone is not null; bone = bone.ParentIndex < 0 ? null : arms[bone.ParentIndex] )
			hold = playing.Arms.GetLocalTransform( time, bone.Index ).ToWorld( hold );

		var bones = clip.Skeleton.Bones;
		var pose = new Transform[bones.Count];
		foreach ( var bone in bones )
		{
			var parent = bone.ParentIndex < 0 ? hold : pose[bone.ParentIndex];
			var local = clip.GetLocalTransform( time, bone.Index );
			if ( Gun.Model.Bones.GetBone( bone.Name ) is { Parent: { } owner } target )
				local.Position += owner.LocalTransform.ToLocal( target.LocalTransform ).Position - bone.LocalTransform.Position;

			if ( bone.Name == "muzzle" && bone.ParentIndex >= 0 && Gun.Model.Bones.GetBone( "silencer" ) is not null
				&& Gun.Model.Bones.GetBone( bones[bone.ParentIndex].Name ) is { } mount )
			{
				var tip = mount.LocalTransform.PointToWorld( local.Position );
				tip.x = Gun.Model.Bounds.Maxs.x;
				local.Position = mount.LocalTransform.PointToLocal( tip );
			}

			pose[bone.Index] = parent.ToWorld( local );
			Gun.TrySetBoneTransform( bone.Name, pose[bone.Index] );
			if ( screen.IsValid() && bone.Name == "weapon" && Gun.Model.Bones.GetBone( "weapon" ) is { } body )
				screen.LocalTransform = pose[bone.Index].ToWorld( body.LocalTransform.ToLocal( Source2Keypad.Placement ) );
			if ( bone.Name.StartsWith( "muzzle_" ) )
				muzzles[bone.Name] = pose[bone.Index].Position;
			if ( (bone.Name == "muzzle" || bone.Name == (left ? "muzzle_l" : "muzzle_r")) && MuzzleGameObject.IsValid() )
				MuzzleGameObject.LocalPosition = pose[bone.Index].Position;
		}

		foreach ( var bone in Gun.Model.Bones.AllBones )
		{
			if ( bone.Parent is null && !bones.Any( x => x.Name == bone.Name ) )
				Gun.SetBoneTransform( bone, global::Transform.Zero.WithScale( 0 ) );
		}
	}

	private void Play( string role, string fallback = "idle" )
	{
		var clip = Clips.FirstOrDefault( x => x.Role == role ) ?? Clips.FirstOrDefault( x => x.Role == fallback );
		if ( clip?.Arms is null || !Renderer.IsValid() )
			return;

		playing = clip;
		started = 0;
		heard = 0;
		if ( !graphs.TryGetValue( clip.Arms, out var graph ) )
		{
			var builder = Graph.Builder.WithSkeleton( clip.Arms.Skeleton );
			var root = builder.TimeControlledClip( clip.Arms, builder.FloatParameter( "time", 0, 1 ) );
			graphs[clip.Arms] = graph = builder.Create( root, $"{clip.Arms.ResourcePath}.view.ag" );
		}
		Renderer.Animation.Graph = graph;
	}
}
