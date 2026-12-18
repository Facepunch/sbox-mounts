using System;

namespace Source1.Tf2;

/// <summary>RED and BLU versions of the class weapons whose viewmodels show the player's sleeves.</summary>
internal static class TeamWeapons
{
	/// <summary>Skin 1 of TF2's class viewmodels (v_wrench_engineer, v_builder_engineer, v_pda_engineer) is the BLU sleeve.</summary>
	const string BlueSkin = "Skin 1";

	/// <summary>
	/// <see cref="EntityPrefab.WeaponSet{T}"/> twice: RED keeps <paramref name="name"/>, BLU adds a _blu suffix,
	/// the same naming as the buildings and characters.
	/// </summary>
	public static IEnumerable<EntityDefinition> Pair<T>( int slot, string name, string title, string worldModel, string viewModel,
		Action<T> configure, Action<SourceViewModel> configureView = null ) where T : Weapon, new()
	{
		foreach ( var blue in new[] { false, true } )
		{
			var definitions = EntityPrefab.WeaponSet<T>( "tf2", (WeaponBucket)slot, blue ? $"{name}_blu" : name, $"{title} ({(blue ? "BLU" : "RED")})",
				worldModel, viewModel, w =>
				{
					configure( w );
					// Slots are numbered from 0 like GMod's SWEP.Slot, so slot 3 is the 4 key.
					w.PreferredSlot = slot;
				}, v =>
				{
					configureView?.Invoke( v );
					if ( blue ) v.Renderer.MaterialGroup = BlueSkin;
					// Once the holder picks a team in the team menu, the sleeve follows that instead.
					var sleeve = v.GameObject.AddComponent<TeamSleeve>();
					sleeve.Renderer = v.Renderer;
					sleeve.Blue = blue;
					foreach ( var part in v.GameObject.GetComponentsInChildren<Tf2CModel>( true ) ) part.Blue = blue;
				} );
			foreach ( var definition in definitions ) yield return definition;
		}
	}
}

/// <summary>Swaps a class viewmodel's sleeve to the holder's team, once they have picked one.</summary>
[Hide]
public sealed class TeamSleeve : Component
{
	/// <summary>The sleeve this weapon shows until its holder picks a team.</summary>
	[Property] public bool Blue { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() ) return;
		var player = GetComponentInParent<PlayerController>();
		var blue = Tf2Teams.HasTeam( player ) ? Tf2Teams.IsBlue( player ) : Blue;
		var group = blue ? "Skin 1" : "Skin 0";
		if ( Renderer.MaterialGroup != group ) Renderer.MaterialGroup = group;
	}
}

/// <summary>
/// A TF2 c_model weapon on class arms. TF2's newer weapons have no v_model of their own: the class's c_&lt;class&gt;_arms carry
/// the animations and the weapon's c_model is bone-merged onto them. This follows the arms' visibility and the holder's team.
/// </summary>
[Hide]
public sealed class Tf2CModel : Component
{
	/// <summary>Sets up a c_model weapon's viewmodel: the class's arms play the weapon's animation set, with the weapon on them.</summary>
	internal static Action<SourceViewModel> View( string activityPrefix, string model ) => v =>
	{
		v.ReplaceHands = false;
		v.FieldOfView = 54;
		v.ActivityPrefix = activityPrefix;
		Attach( v, model );
	};

	/// <summary>Where a c_model weapon's muzzle is in its first-person view, such as a flamethrower's nozzle or a medigun's tip.</summary>
	public static Vector3? MuzzleOf( BaseCombatWeapon weapon ) =>
		weapon?.WeaponModel is SourceViewModel view && view.GameObject.GetComponentInChildren<Tf2CModel>( true )?.Renderer is { } renderer
			&& renderer.GetAttachment( "muzzle" ) is { } muzzle ? muzzle.Position : null;

	[Property] public bool Blue { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public SkinnedModelRenderer Arms { get; set; }
	[Property] public string ModelPath { get; set; }

	/// <summary>Adds <paramref name="weaponModel"/> (a TF2 path) to a viewmodel whose model is a class's c_arms.</summary>
	public static void Attach( SourceViewModel view, string weaponModel )
	{
		var go = new GameObject( view.Renderer.GameObject, false, "c_model" );
		go.NetworkMode = NetworkMode.Never;
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.BoneMergeTarget = view.Renderer;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		// Loaded directly rather than through MountedModel, which would mirror it for a left-handed weapon script while the
		// arms it is merged onto stay as built.
		var part = go.AddComponent<Tf2CModel>();
		part.ModelPath = weaponModel;
		part.Renderer = renderer;
		part.Arms = view.Renderer;
		go.Enabled = true;
	}

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() || !Arms.IsValid() ) return;
		if ( Renderer.Model is null && !string.IsNullOrEmpty( ModelPath ) ) Renderer.Model = Model.Load( $"mount://tf2/{ModelPath}.vmdl" );
		Renderer.RenderOptions.Game = Arms.RenderOptions.Game;
		Renderer.RenderOptions.Overlay = Arms.RenderOptions.Overlay;
		Renderer.Enabled = Arms.Enabled;
		var player = GetComponentInParent<PlayerController>();
		var blue = Tf2Teams.HasTeam( player ) ? Tf2Teams.IsBlue( player ) : Blue;
		var group = blue ? "Skin 1" : "Skin 0";
		if ( Renderer.Model is { MaterialGroupCount: >= 2 } && Renderer.MaterialGroup != group ) Renderer.MaterialGroup = group;
	}
}
