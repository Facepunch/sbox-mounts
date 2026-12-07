using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnrealEngine2.Base;
using UnrealEngine2.KillingFloor.Prefabs;
using UnrealEngine2.KillingFloor.Weapons;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Editor tool for placing weapon muzzles (see <c>Weapons/MuzzlePlacement.cs</c>): add it to an object in a scene of
/// your own. <b>Build</b> lays out every KF weapon in a grid. Each gets a
/// <see cref="KfMuzzleRig"/> for its first-person mesh and one for its third-person mesh, each with a red <c>Muzzle</c>
/// object (cyan for the left gun of dual pistols). Move the Muzzle objects to the barrels' ends with the move gizmo and
/// save the scene. <b>Export</b> prints the tables to paste into <c>MuzzlePlacement.cs</c>.
/// </summary>
[Title( "Killing Floor Muzzle Tuner" )]
[Category( "Killing Floor" )]
[Icon( "my_location" )]
public sealed class KfMuzzleTuner : Component, Component.ExecuteInEditor
{
	/// <summary>Only build weapons whose class name contains this (e.g. "gold"); empty for all.</summary>
	[Property] public string Filter { get; set; }
	/// <summary>Weapons per row.</summary>
	[Property, Range( 1, 20 )] public int Columns { get; set; } = 6;
	/// <summary>Distance between weapons side by side, in inches (the third-person mesh sits halfway between).</summary>
	[Property] public float Spacing { get; set; } = 120;
	/// <summary>Distance between rows, in inches. First-person meshes reach well over 100 inches forward of their origin.</summary>
	[Property] public float RowSpacing { get; set; } = 220;

	internal static GameMount Mount => Sandbox.Mounting.Directory.Get( "killingfloor" ) as GameMount;

	IEnumerable<KfMuzzleRig> Rigs => GetComponentsInChildren<KfMuzzleRig>( true );

	/// <summary>Rebuilds the gallery. Muzzles already placed keep their positions; new ones start from the table.</summary>
	[Button( "Build" )]
	public void Build()
	{
		if ( Mount is not { IsMounted: true } mount ) { Log.Warning( "Killing Floor isn't mounted." ); return; }
		var placed = new Dictionary<string, Vector3>( StringComparer.OrdinalIgnoreCase );
		foreach ( var rig in Rigs )
		{
			placed[Key( rig.WeaponClass, rig.ThirdPerson, false )] = rig.Offset;
			placed[Key( rig.WeaponClass, rig.ThirdPerson, true )] = rig.LeftOffset;
		}
		foreach ( var child in GameObject.Children.ToArray() ) child.Destroy();

		var weapons = mount.Weapons
			.Where( w => string.IsNullOrWhiteSpace( Filter ) || w.ClassName.Contains( Filter.Trim(), StringComparison.OrdinalIgnoreCase ) )
			.OrderBy( w => w.ClassName, StringComparer.OrdinalIgnoreCase ).ToList();
		int columns = Math.Max( 1, Columns ), built = 0;
		foreach ( var weapon in weapons )
		{
			// Rows run away from the origin along +X, columns to the right (-Y), so the grid reads left to right.
			var slot = new GameObject( GameObject, true, weapon.ClassName )
			{
				LocalPosition = new Vector3( (built / columns) * RowSpacing, -(built % columns) * Spacing, 0 ),
			};
			bool any = Rig( slot, weapon, thirdPerson: false, Vector3.Zero );
			if ( weapon.WorldMesh is not null ) any |= Rig( slot, weapon, thirdPerson: true, new Vector3( 0, -Spacing * 0.5f, 0 ) );
			// Weapons with no muzzle bone at all (melee, syringe, welder, pipe bomb) shoot nothing to place.
			if ( any ) built++;
			else slot.Destroy();
		}
		Log.Info( $"Muzzle tuning: built {built} weapon(s)." );

		bool Rig( GameObject slot, WeaponInfo weapon, bool thirdPerson, Vector3 position )
		{
			var go = new GameObject( slot, true, thirdPerson ? "Third Person" : "First Person" ) { LocalPosition = position };
			var rig = go.AddComponent<KfMuzzleRig>();
			rig.WeaponClass = weapon.ClassName;
			rig.ThirdPerson = thirdPerson;
			if ( rig.Setup(
				placed.TryGetValue( Key( weapon.ClassName, thirdPerson, false ), out var right ) ? right : MuzzlePlacement.For( weapon, thirdPerson ),
				placed.TryGetValue( Key( weapon.ClassName, thirdPerson, true ), out var left ) ? left : MuzzlePlacement.For( weapon, thirdPerson, left: true ) ) )
				return true;
			go.Destroy();
			return false;
		}
	}

	/// <summary>Prints the three <c>MuzzlePlacement</c> tables (moved muzzles only), ready to paste.</summary>
	[Button( "Export" )]
	public void Export() => Log.Info( ExportText() );

	internal string ExportText()
	{
		var rigs = Rigs.OrderBy( r => r.WeaponClass, StringComparer.OrdinalIgnoreCase ).ToList();
		var text = new StringBuilder( "Paste into Weapons/MuzzlePlacement.cs:\n" );
		Table( "View", rigs.Where( r => !r.ThirdPerson ).Select( r => (r.WeaponClass, r.Offset) ) );
		Table( "ViewLeft", rigs.Where( r => !r.ThirdPerson && r.IsDual ).Select( r => (r.WeaponClass, r.LeftOffset) ) );
		Table( "World", rigs.Where( r => r.ThirdPerson ).Select( r => (r.WeaponClass, r.Offset) ) );
		return text.ToString();

		void Table( string name, IEnumerable<(string Class, Vector3 Offset)> entries )
		{
			text.Append( $"\t// {name}\n" );
			foreach ( var (cls, o) in entries.Where( e => e.Offset.Length > 0.01f ) )
				text.Append( $"\t\t[\"{cls}\"] = new( {F( o.x )}f, {F( o.y )}f, {F( o.z )}f ),\n" );
		}
	}

	internal static string F( float v ) => v.ToString( "0.##", System.Globalization.CultureInfo.InvariantCulture );

	static string Key( string weaponClass, bool thirdPerson, bool left ) => $"{weaponClass}|{thirdPerson}|{left}";
}

/// <summary>
/// One weapon mesh in the muzzle tuning scene (<see cref="KfMuzzleTuner"/>). It draws the mesh (not saved: rebuilt from
/// the mount whenever the scene opens), and keeps <see cref="Offset"/> equal to where its <c>Muzzle</c> object sits in
/// KF's muzzle bone's space, which is what <c>MuzzlePlacement</c> stores. The mesh is in its bind pose; since the offset
/// is relative to the bone, it holds in every animation.
/// </summary>
[Title( "Killing Floor Muzzle Rig" )]
[Category( "Killing Floor" )]
[Icon( "my_location" )]
public sealed class KfMuzzleRig : Component, Component.ExecuteInEditor
{
	[Property, ReadOnly] public string WeaponClass { get; set; }
	[Property, ReadOnly] public bool ThirdPerson { get; set; }
	/// <summary>The muzzle in the bone's space: the value for <c>MuzzlePlacement</c>. Follows <see cref="Handle"/>.</summary>
	[Property, ReadOnly] public Vector3 Offset { get; set; }
	/// <summary>The left gun's muzzle on dual pistols. Follows <see cref="LeftHandle"/>.</summary>
	[Property, ReadOnly] public Vector3 LeftOffset { get; set; }
	/// <summary>The object to move to the barrel's end.</summary>
	[Property] public GameObject Handle { get; set; }
	[Property] public GameObject LeftHandle { get; set; }

	SkinnedModelRenderer _renderer;
	string _bone, _leftBone;

	public bool IsDual => LeftHandle.IsValid();

	/// <summary>Creates the mesh and the Muzzle object(s), placed at these bone-space offsets.</summary>
	/// <returns>False when the mesh has no muzzle bone (melee weapons, the syringe, welder and pipe bomb).</returns>
	internal bool Setup( Vector3 offset, Vector3 leftOffset )
	{
		if ( !CreateMesh( out var weapon ) || Bone( false ) is null ) return false;
		Offset = offset;
		LeftOffset = leftOffset;
		Handle = MakeHandle( "Muzzle", left: false );
		if ( KfWeaponSockets.IsDual( weapon, ThirdPerson ) && _leftBone is not null ) LeftHandle = MakeHandle( "Muzzle (Left)", left: true );
		Follow();
		return true;

		GameObject MakeHandle( string name, bool left )
		{
			var go = new GameObject( GameObject, true, name );
			go.AddComponent<KfMuzzleHandle>().Left = left;
			if ( Bone( left ) is { } bone ) go.WorldPosition = bone.PointToWorld( left ? leftOffset : offset );
			return go;
		}
	}

	protected override void OnEnabled() => CreateMesh( out _ );

	protected override void OnDisabled()
	{
		if ( _renderer.IsValid() ) _renderer.GameObject.Destroy();
		_renderer = null;
	}

	protected override void OnUpdate()
	{
		// The scene can open before the mount has finished loading: keep trying now and then.
		if ( !_renderer.IsValid() && _sinceTried > 2 ) { _sinceTried = 0; CreateMesh( out _ ); }
		Follow();
	}

	TimeSince _sinceTried;

	/// <summary>Updates the offsets from where the Muzzle objects are now.</summary>
	void Follow()
	{
		if ( Handle.IsValid() && Bone( false ) is { } bone ) Offset = Round( bone.PointToLocal( Handle.WorldPosition ), Offset );
		if ( LeftHandle.IsValid() && Bone( true ) is { } left ) LeftOffset = Round( left.PointToLocal( LeftHandle.WorldPosition ), LeftOffset );
	}

	/// <summary>Keeps the stored value unless it really moved, so float noise doesn't rewrite it every frame.</summary>
	static Vector3 Round( Vector3 value, Vector3 current ) => value.Distance( current ) < 0.001f ? current : value;

	/// <summary>The muzzle bone's world transform in the mesh's bind pose, or null.</summary>
	internal Transform? Bone( bool left )
	{
		var name = left ? _leftBone : _bone;
		if ( name is null || !_renderer.IsValid() ) return null;
		return _renderer.WorldTransform.ToWorld( _renderer.Model.GetBoneTransform( name ) );
	}

	bool CreateMesh( out WeaponInfo weapon )
	{
		weapon = null;
		var mount = KfMuzzleTuner.Mount;
		if ( mount is not { IsMounted: true } || string.IsNullOrEmpty( WeaponClass ) ) return false;
		weapon = mount.Weapons.FirstOrDefault( w => w.ClassName.Equals( WeaponClass, StringComparison.OrdinalIgnoreCase ) );
		if ( weapon is null ) return false;
		if ( _renderer.IsValid() ) return true;

		var model = Model.Load( mount.Url( ThirdPerson ? weapon.WorldMesh : weapon.ViewMesh ) );
		if ( model is not { IsError: false } ) return false;
		var go = new GameObject( GameObject, true, "Mesh (not saved)" )
		{
			Flags = GameObjectFlags.NotSaved,
			LocalTransform = ThirdPerson ? HoldPlacement.For( weapon ) : global::Transform.Zero,
		};
		_renderer = go.AddComponent<SkinnedModelRenderer>();
		_renderer.Model = model;
		_renderer.UseAnimGraph = false;
		var skins = mount.ResolveMaterials( ThirdPerson ? weapon.WorldSkins : weapon.ViewSkins );
		ModelSkins.Apply( _renderer, mount.Ident, skins, mount.ModelMaterial );
		if ( KfStockMaterials.Enabled ) KfStockMaterials.Apply( _renderer );
		// KF's own arms only get in the way here (in game they're swapped for the s&box arms anyway).
		if ( !ThirdPerson )
			foreach ( var slot in KfViewModelHands.FindArmSlots( model, weapon.SleeveSlot, skins ) )
				_renderer.Materials.SetOverride( slot, KfViewModelHands.Hidden );
		_bone = KfWeaponSockets.FindBone( model, KfWeaponSockets.MuzzleBones( weapon, left: false ) )?.Name;
		_leftBone = KfWeaponSockets.IsDual( weapon, ThirdPerson ) ? KfWeaponSockets.FindBone( model, KfWeaponSockets.MuzzleBones( weapon, left: true ) )?.Name : null;
		return true;
	}

	protected override void DrawGizmos()
	{
		if ( Bone( false ) is not { } bone ) return;
		// Gizmos draw in this object's space.
		var local = WorldTransform;
		Gizmo.Draw.IgnoreDepth = true;
		// Name labels only nearby, or the whole gallery's labels pile up on screen. ScreenText takes a world position.
		if ( Gizmo.CameraTransform.Position.Distance( bone.Position ) < 250 )
		{
			Gizmo.Draw.Color = Color.White;
			Gizmo.Draw.ScreenText( $"{WeaponClass} {(ThirdPerson ? "3P" : "1P")}", bone.Position + Vector3.Up * 3, Vector2.Zero, size: 14 );
		}
		Mark( bone, Handle );
		if ( Bone( true ) is { } left ) Mark( left, LeftHandle );

		void Mark( Transform b, GameObject handle )
		{
			// KF's own bone (where the muzzle is with no entry), and a line to where it's been moved.
			var origin = local.PointToLocal( b.Position );
			Gizmo.Draw.Color = Color.Yellow.WithAlpha( 0.8f );
			Gizmo.Draw.LineSphere( origin, 0.4f, 8 );
			if ( handle.IsValid() ) Gizmo.Draw.Line( origin, local.PointToLocal( handle.WorldPosition ) );
		}
	}
}

/// <summary>A muzzle to drag in the tuning scene: drawn as a red (cyan for the left gun) ball you can click to select.</summary>
[Title( "Killing Floor Muzzle Handle" )]
[Category( "Killing Floor" )]
[Icon( "my_location" )]
public sealed class KfMuzzleHandle : Component
{
	[Property] public bool Left { get; set; }

	protected override void DrawGizmos()
	{
		Gizmo.Draw.IgnoreDepth = true;
		Gizmo.Draw.Color = (Left ? Color.Cyan : Color.Red).WithAlpha( Gizmo.IsSelected ? 1 : 0.85f );
		Gizmo.Draw.SolidSphere( Vector3.Zero, 0.6f, 12, 12 );
		Gizmo.Hitbox.Sphere( new Sphere( Vector3.Zero, 1.5f ) );
	}
}
