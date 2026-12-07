using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Draws s&amp;box's first-person arms on a Killing Floor viewmodel in place of KF's own arms, following KF's animation.
/// This is the same method the Source mount uses for its weapons (see <c>SourceEngine/Code/Gameplay/Source/ViewModelHands.cs</c>
/// and the Sandbox game's <c>MountedHands.cs</c>): hide the game's arm material, add the citizen first-person arms model,
/// and drive its bones from the game's arm bones every frame.
/// <para>
/// KF's viewmodel arms use <c>Hands_*</c> bones (Collarbone, Arm1 = upper arm, Arm2 = forearm, ArmPalm, Thumb1-3,
/// Finger11-13 index, Finger21-23 middle, Finger31-34 ring and Finger41-44 pinky, whose first bone is a metacarpal).
/// Each citizen bone takes its orientation from a frame built out of KF landmark positions (bone direction and the
/// knuckle line), so the two skeletons' different bind poses don't matter. The arm chain also takes KF's positions so
/// the hands stay on the weapon; finger bones keep the citizen's lengths.
/// </para>
/// </summary>
[Title( "Killing Floor View Model Hands" )]
[Category( "Killing Floor" )]
[Icon( "back_hand" )]
public sealed class KfViewModelHands : Component
{
	/// <summary>The convar a game sets to choose the arms model used while <see cref="SboxHands"/> is on.</summary>
	public const string HandsVariable = "killingfloor_viewmodel_hands";

	/// <summary>The convar that switches between s&amp;box arms (<see cref="Hands"/>) and Killing Floor's own arms.</summary>
	public const string SboxHandsVariable = "killingfloor_sbox_hands";

	[ConVar( SboxHandsVariable, Help = "Draw s&box arms (the killingfloor_viewmodel_hands model) on Killing Floor viewmodels instead of KF's own arms." )]
	public static bool SboxHands { get; set; } = true;

	[ConVar( HandsVariable, Help = "First-person arms model (.vmdl) drawn in place of Killing Floor's viewmodel arms while killingfloor_sbox_hands is on. killingfloor_list hands shows the ones that fit." )]
	public static string Hands { get; set; } = "weapons/shared/first_person/v_first_person_arms_human.vmdl";

	/// <summary>The arms model to draw now, or null for KF's own arms.</summary>
	static string ActiveHands => SboxHands && !string.IsNullOrWhiteSpace( Hands ) ? Hands : null;

	/// <summary>The KF viewmodel renderer.</summary>
	[Property] public SkinnedModelRenderer Source { get; set; }
	/// <summary>Material slots of the KF viewmodel that hold its arms and sleeves, hidden while the replacement arms show.</summary>
	[Property] public List<int> ArmSlots { get; set; } = new();

	SkinnedModelRenderer _arms;
	Rig _rig;
	string _shownHands;
	static Material _hidden;

	protected override void OnEnabled() => Configure();

	protected override void OnDisabled() => Release();

	protected override void OnUpdate()
	{
		if ( _shownHands != ActiveHands ) Configure();
	}

	void Configure()
	{
		Release();
		_shownHands = ActiveHands;
		if ( !Source.IsValid() || Source.Model is not { IsError: false } || _shownHands is null ) return;
		var model = Model.Load( _shownHands );
		if ( model is not { IsError: false } ) return;
		var rig = Rig.Create( Source.Model, model );
		if ( rig is null ) return;

		var go = new GameObject( Source.GameObject, true, "Sandbox arms" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved };
		go.LocalScale = rig.Scale;
		_arms = go.AddComponent<SkinnedModelRenderer>();
		_arms.Model = model;
		_arms.BodyGroups = model.Parts.DefaultMask;
		_arms.UseAnimGraph = false;
		_arms.RenderType = ModelRenderer.ShadowRenderType.Off;
		_arms.RenderOptions.Game = Source.RenderOptions.Game;
		_arms.RenderOptions.Overlay = Source.RenderOptions.Overlay;
		_rig = rig;

		foreach ( var slot in ArmSlots )
			if ( slot >= 0 && slot < Source.Model.Materials.Length ) Source.Materials.SetOverride( slot, Hidden );
	}

	/// <summary>
	/// Models in the game's file system that can stand in for KF's arms: those named with "arms" or "hand" (so weapon
	/// viewmodels, which also carry arm bones, are left out) with the citizen arm bones <see cref="Rig"/> drives.
	/// Models only in cloud packages or other mounts aren't found.
	/// </summary>
	internal static List<string> FindArmsModels()
	{
		var found = new SortedSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in FileSystem.Mounted.FindFile( "/", "*.vmdl_c", true ) )
		{
			var path = file.TrimStart( '/' )[..^2];
			var name = System.IO.Path.GetFileNameWithoutExtension( path );
			// "arms", not "arm": full-body outfits such as medieval_armour share the citizen skeleton.
			if ( !name.Contains( "arms", StringComparison.OrdinalIgnoreCase ) && !name.Contains( "hand", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( Model.Load( path ) is not { IsError: false } model ) continue;
			if ( model.Bones.GetBone( "hand_R" ) is null || model.Bones.GetBone( "arm_lower_R" ) is null ) continue;
			found.Add( path );
		}
		return [.. found];
	}

	/// <summary>A see-through material for hiding KF's own arm slots.</summary>
	internal static Material Hidden => _hidden ??= CreateHiddenMaterial();

	/// <summary>The view model's material slots that hold KF's arms and sleeves (<paramref name="skins"/>: the class's resolved skins).</summary>
	internal static List<int> FindArmSlots( Model model, int sleeveSlot, string[] skins )
	{
		var slots = new List<int>();
		var materials = model.Materials;
		for ( int i = 0; i < materials.Length; i++ )
		{
			var name = materials[i]?.Name ?? "";
			bool overridden = skins is not null && i < skins.Length && skins[i] is not null;
			// KF's arm textures live in "hands" groups; the sleeve slot (SleeveNum) is re-skinned per character in KF.
			if ( name.Contains( "/hands/", StringComparison.OrdinalIgnoreCase ) || name.Contains( "sleeve", StringComparison.OrdinalIgnoreCase )
				|| (i == sleeveSlot && !overridden) )
				slots.Add( i );
		}
		return slots;
	}

	static Material CreateHiddenMaterial()
	{
		var hidden = Material.Create( "killingfloor_hidden_arms", "shaders/complex.shader" );
		hidden.SetFeature( "F_ALPHA_TEST", 1 );
		hidden.Set( "g_tColor", Texture.Transparent );
		return hidden;
	}

	void Release()
	{
		if ( Source.IsValid() )
			foreach ( var slot in ArmSlots ) Source.Materials.SetOverride( slot, null );
		if ( _arms.IsValid() ) _arms.GameObject.Destroy();
		_arms = null;
		_rig = null;
	}

	protected override void OnPreRender()
	{
		if ( _rig is null || !_arms.IsValid() || !Source.IsValid() ) return;
		_arms.RenderOptions.Overlay = Source.RenderOptions.Overlay;
		_arms.RenderOptions.Game = Source.RenderOptions.Game;
		// KF bone poses in the arms' model space. The world-space bones were baked with the transform the scene model
		// had when the animation updated, before the weapon moved the viewmodel to this frame's camera. Undoing that
		// same transform (not the GameObject's newer one) gives true model space, so the arms don't trail the gun.
		var world = Source.GetBoneTransforms( true );
		if ( world is null || world.Length == 0 || Source.SceneModel is not { } scene ) return;
		var baked = scene.Transform;
		var arms = _arms.LocalTransform;
		_rig.Apply( _arms, i => arms.ToLocal( baked.ToLocal( world[i] ) ) );
	}

	/// <summary>The bone mapping between a KF viewmodel and the citizen arms, computed once per model pair.</summary>
	sealed class Rig
	{
		enum Mode { Arm, Finger, Follow }

		sealed class Joint
		{
			public BoneCollection.Bone Bone;
			public Mode Mode;
			public int Source = -1;
			// KF bones that frame this bone: forward is To - From, the side axis is SideA - SideB.
			public int From = -1, To = -1, SideA = -1, SideB = -1;
			public Rotation Offset;
			public Transform BindLocal;
		}

		public float Scale { get; private init; }
		Joint[] _joints;

		/// <summary>KF <c>Hands_{side}...</c> bone suffixes and the citizen bones (without <c>_L</c>/<c>_R</c>) they drive.</summary>
		static readonly (string Kf, string Citizen, Mode Mode)[] Map =
		[
			("ArmCollarbone", "clavicle", Mode.Arm), ("Arm1", "arm_upper", Mode.Arm), ("Arm2", "arm_lower", Mode.Arm), ("ArmPalm", "hand", Mode.Arm),
			("ArmThumb1", "finger_thumb_0", Mode.Finger), ("ArmThumb2", "finger_thumb_1", Mode.Finger), ("ArmThumb3", "finger_thumb_2", Mode.Finger),
			("ArmFinger11", "finger_index_0", Mode.Finger), ("ArmFinger12", "finger_index_1", Mode.Finger), ("ArmFinger13", "finger_index_2", Mode.Finger),
			("ArmFinger21", "finger_middle_0", Mode.Finger), ("ArmFinger22", "finger_middle_1", Mode.Finger), ("ArmFinger23", "finger_middle_2", Mode.Finger),
			("ArmFinger31", "finger_ring_meta", Mode.Finger), ("ArmFinger32", "finger_ring_0", Mode.Finger), ("ArmFinger33", "finger_ring_1", Mode.Finger), ("ArmFinger34", "finger_ring_2", Mode.Finger),
			("ArmFinger41", "finger_pinky_meta", Mode.Finger), ("ArmFinger42", "finger_pinky_0", Mode.Finger), ("ArmFinger43", "finger_pinky_1", Mode.Finger), ("ArmFinger44", "finger_pinky_2", Mode.Finger),
		];

		static string CitizenOf( string kf ) => Array.Find( Map, m => m.Kf == kf ).Citizen;

		/// <summary>The landmarks (KF suffixes) framing a bone: its direction, then the knuckle line or arm bend for roll.</summary>
		static (string From, string To, string SideA, string SideB) Landmarks( string kf, Func<string, bool> exists, Func<string, string> parentOf )
		{
			string next = kf switch
			{
				"ArmCollarbone" => "Arm1",
				"Arm1" => "Arm2",
				"Arm2" => "ArmPalm",
				"ArmPalm" => "ArmFinger21",
				_ => char.IsDigit( kf[^1] ) && exists( kf[..^1] + (char)(kf[^1] + 1) ) ? kf[..^1] + (char)(kf[^1] + 1) : null,
			};
			var (from, to) = next is null ? (parentOf( kf ), kf) : (kf, next);
			// Upper arm and collarbone roll with the elbow bend; everything else with the index-to-pinky knuckle line.
			return kf is "Arm1" or "ArmCollarbone" ? (from, to, "ArmPalm", "Arm2") : (from, to, "ArmFinger11", "ArmFinger42");
		}

		public static Rig Create( Model kf, Model arms )
		{
			int Kf( string side, string name ) => kf.Bones.GetBone( $"Hands_{side}{name}" )?.Index ?? -1;
			if ( Kf( "R", "ArmPalm" ) < 0 && Kf( "L", "ArmPalm" ) < 0 ) return null;
			if ( arms.Bones.GetBone( "hand_R" ) is null || arms.Bones.GetBone( "arm_lower_R" ) is null ) return null;

			// Scale the citizen arms to KF's forearm length so the hands are as big as KF's on screen.
			float kfForearm = 0, citizenForearm = 0;
			foreach ( var side in new[] { "L", "R" } )
			{
				int elbow = Kf( side, "Arm2" ), wrist = Kf( side, "ArmPalm" );
				var cElbow = arms.Bones.GetBone( $"arm_lower_{side}" );
				var cWrist = arms.Bones.GetBone( $"hand_{side}" );
				if ( elbow < 0 || wrist < 0 || cElbow is null || cWrist is null ) continue;
				kfForearm += kf.Bones.AllBones[elbow].LocalTransform.Position.Distance( kf.Bones.AllBones[wrist].LocalTransform.Position );
				citizenForearm += cElbow.LocalTransform.Position.Distance( cWrist.LocalTransform.Position );
			}
			float scale = citizenForearm > 0 ? kfForearm / citizenForearm : 1;
			var kfBones = kf.Bones.AllBones;

			var joints = new List<Joint>();
			foreach ( var bone in arms.Bones.AllBones )
			{
				var joint = new Joint { Bone = bone, Mode = Mode.Follow };
				joint.BindLocal = bone.Parent is null ? bone.LocalTransform : bone.Parent.LocalTransform.ToLocal( bone.LocalTransform );
				joints.Add( joint );
				var side = bone.Name.EndsWith( "_L" ) ? "L" : bone.Name.EndsWith( "_R" ) ? "R" : null;
				if ( side is null ) continue;
				var entry = Array.Find( Map, m => m.Citizen == bone.Name[..^2] );
				if ( entry.Kf is null || Kf( side, entry.Kf ) < 0 ) continue;

				string ParentOf( string name ) => kfBones[Kf( side, name )].Parent?.Name is { } p && p.StartsWith( $"Hands_{side}" ) ? p[$"Hands_{side}".Length..] : null;
				var marks = Landmarks( entry.Kf, n => Kf( side, n ) >= 0, ParentOf );
				string[] names = [marks.From, marks.To, marks.SideA, marks.SideB];
				int[] kfIndex = Array.ConvertAll( names, n => n is null ? -1 : Kf( side, n ) );
				var citizen = Array.ConvertAll( names, n => n is null || CitizenOf( n ) is not { } c ? null : arms.Bones.GetBone( $"{c}_{side}" ) );
				if ( Array.IndexOf( kfIndex, -1 ) >= 0 || Array.IndexOf( citizen, null ) >= 0 ) continue;

				var kfFrame = Basis( kfBones[kfIndex[0]].LocalTransform.Position, kfBones[kfIndex[1]].LocalTransform.Position, kfBones[kfIndex[2]].LocalTransform.Position, kfBones[kfIndex[3]].LocalTransform.Position );
				var citizenFrame = Basis( citizen[0].LocalTransform.Position, citizen[1].LocalTransform.Position, citizen[2].LocalTransform.Position, citizen[3].LocalTransform.Position );
				if ( kfFrame is null || citizenFrame is null ) continue;
				joint.Mode = entry.Mode;
				joint.Source = Kf( side, entry.Kf );
				(joint.From, joint.To, joint.SideA, joint.SideB) = (kfIndex[0], kfIndex[1], kfIndex[2], kfIndex[3]);
				// Offset takes the landmark frame to the citizen bone's own orientation (measured on the citizen bind pose).
				joint.Offset = citizenFrame.Value.Inverse * bone.LocalTransform.Rotation;
			}
			return new Rig { Scale = scale, _joints = [.. joints] };
		}

		static Rotation? Basis( Vector3 from, Vector3 to, Vector3 sideA, Vector3 sideB )
		{
			var forward = to - from;
			var side = sideA - sideB;
			if ( forward.LengthSquared < 1e-8f || side.LengthSquared < 1e-8f ) return null;
			var up = Vector3.Cross( forward.Normal, side.Normal );
			if ( up.LengthSquared < 1e-6f ) return null;
			return Rotation.LookAt( forward.Normal, up.Normal );
		}

		/// <summary>Poses the arms from the KF bone poses, given in the arms' model space.</summary>
		public void Apply( SkinnedModelRenderer arms, Func<int, Transform> source )
		{
			var pose = new Transform[_joints.Length];
			for ( int i = 0; i < _joints.Length; i++ )
			{
				var joint = _joints[i];
				var follow = joint.Bone.Parent is null ? joint.Bone.LocalTransform : pose[joint.Bone.Parent.Index].ToWorld( joint.BindLocal );
				pose[i] = follow;
				if ( joint.Mode == Mode.Follow ) continue;
				var frame = Basis( source( joint.From ).Position, source( joint.To ).Position, source( joint.SideA ).Position, source( joint.SideB ).Position );
				if ( frame is null ) continue;
				var position = joint.Mode == Mode.Arm ? source( joint.Source ).Position : follow.Position;
				pose[i] = new Transform( position, frame.Value * joint.Offset );
			}
			for ( int i = 0; i < pose.Length; i++ ) arms.SetBoneTransform( _joints[i].Bone, pose[i] );
		}
	}
}
