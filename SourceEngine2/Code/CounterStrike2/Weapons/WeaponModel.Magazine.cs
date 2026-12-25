using Sandbox;
using System.Text.Json.Serialization;

namespace SourceEngine2.CounterStrike2;

public sealed partial class WeaponModel
{
	[Sandbox.ModelEditor.GameData( "weapon_metadata" ), Hide]
	struct Metadata
	{
		[JsonPropertyName( "magazine_model" )] public string Magazine { get; set; }
	}

	[Property] public Model MagazineModel { get; set; }

	internal void LoadMagazine()
	{
		if ( Renderer.Model.GetData<Metadata>().Magazine is { Length: > 0 } path )
			MagazineModel = Model.Load( $"mount://cs2/{path}" );
	}

	internal static bool IsMagazineDrop( Base.ClipEvent cue ) =>
		cue.Name == "CNmIDEvent" && Field( cue, "m_ID" ) == "WPN_DROP_MAG";

	void DropMagazine( string point )
	{
		if ( MagazineModel is not { IsError: false } || !Weapon.IsValid() ) return;

		switch ( point )
		{
			case "special_elite":
				Drop( "magazine_l" );
				Drop( "magazine_r" );
				break;
			case "special_revolver":
				for ( int i = 1; i <= Weapon.ClipMaxSize; i++ ) Drop( $"cylbullet{i}" );
				break;
			default:
				Drop( point );
				break;
		}

		void Drop( string anchor )
		{
			if ( !Renderer.TryGetBoneTransform( anchor, out var pose ) )
			{
				if ( Renderer.GetAttachment( anchor ) is not { } attachment ) return;
				pose = attachment;
			}

			// The animated magazine can be on the far side of a wall, especially in first person.
			var bounds = MagazineModel.Bounds.AddBBox( MagazineModel.PhysicsBounds );
			var rotation = pose.Rotation.Normal;
			var origin = Weapon.Owner?.EyeTransform.Position ?? Weapon.AimRay.Position;
			var exit = Scene.Trace.Box( bounds, origin, pose.Position ).Rotated( rotation )
				.IgnoreGameObjectHierarchy( Weapon.Holder?.GameObject ?? Weapon.GameObject )
				.IgnoreDynamic().WithoutTags( "trigger", "playerclip" ).Run();
			if ( exit.StartedSolid ) return;

			var go = new GameObject( false, "Magazine" )
			{
				NetworkMode = NetworkMode.Never,
				WorldTransform = new Transform( exit.EndPosition, rotation )
			};
			go.Tags.Add( "debris" );
			var gib = go.AddComponent<Gib>();
			gib.Model = MagazineModel;
			gib.FadeTime = 20;
			go.Enabled = true;
			if ( go.GetComponent<Rigidbody>() is not { } body ) return;
			if ( Weapon is Firearm { SilentReload: true } ) body.RigidbodyFlags |= RigidbodyFlags.DisableCollisionSounds;
			if ( Weapon.Owner.IsValid() ) body.Velocity = Weapon.Owner.Velocity;
		}
	}
}
