using System;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;

namespace Prey.Vehicles;

/// <summary>The shuttle for the spawn menu, with a chair for everyone that the level has one for.</summary>
internal sealed class ShuttlePrefab : ResourceLoader<PreyGameMount>
{
	/// <summary>How heavy it is. Enough not to be pushed about, and not so much that it goes through everything.</summary>
	const float Weight = 12000;

	public ShuttlePrefab() => Tags.Add( "item" );

	protected override object Load()
	{
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", "TranStar Shuttle" )
			.WithMetadata( "Group", "Vehicles" )
			.WithMetadata( "Icon", "rocket" )
			.WithMetadata( "PreviewModel", ShuttleModel.Uri );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();

			// Its model comes once it's there, as it takes a while to read the first time
			var root = new GameObject( false, "TranStar Shuttle" ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable", "prey_shuttle" );
			root.AddComponent<ModelRenderer>();
			root.AddComponent<ModelCollider>();
			var body = root.AddComponent<Rigidbody>();
			body.MassOverride = Weight;
			body.OverrideMassCenter = true;
			body.MassCenterOverride = ShuttleSource.At( 0, -6, 1.5f ).Position;
			// Until then there's nothing to it that could lie on the ground
			body.Gravity = false;
			body.EnhancedCcd = true;
			// Those who stand in it aren't run over by its walls
			body.EnableImpactDamage = false;
			root.AddComponent<Shuttle>();

			var exit = new GameObject( root, true, "Exit" ) { LocalPosition = ShuttleSource.At( 5.2f, 1.5f, 0 ).Position };
			// The pilot's is the one with the stick and the lever
			Seat( 0, ShuttleSource.At( -0.76f, 12.84f, 1.94f ), 0.44f, (0, 11.5f, 2.03f), "Fly the shuttle", "rocket", ahead: true );
			Seat( 1, ShuttleSource.At( 0.72f, 12.84f, 1.94f ), 0.44f, (0, 11.5f, 2.03f), "Sit down", "airline_seat_recline_normal", ahead: true );
			for ( int i = 0; i < ShuttleSource.Chairs.Length; i++ )
			{
				var (x, y, z, turn) = ShuttleSource.Chairs[i];
				Seat( i + 2, ShuttleSource.At( x, y, z, turn ), 0.33f, y > 5.6f ? (0, Math.Clamp( y, 6.3f, 8.6f ), 2.52f) : (0, Math.Min( y, 4.8f ), 2.02f), "Sit down", "airline_seat_recline_normal" );
			}

			Door( "Door", ShuttleSource.DoorAt, true, false );
			Door( "Hold door", ShuttleSource.HoldDoorAt, false, true );
			Door( "Engine door", ShuttleSource.EngineDoorAt, false, false );
			root.Enabled = true;

			void Seat( int number, Transform at, float high, (float X, float Y, float Z) aisle, string title, string icon, bool ahead = false )
			{
				float metre = Space.Metre;
				var chair = new GameObject( root, true, number == 0 ? "Pilot's seat" : $"Seat {number}" ) { LocalTransform = at };
				// They sit as if on something about half a metre high, so for a lower one their feet would be under the floor by that much
				var place = new GameObject( chair, true, "Place" ) { LocalPosition = new Vector3( 0, 0, (high - 0.46f) * metre ) };
				var eyes = new GameObject( chair, true, "Eyes" ) { LocalPosition = new Vector3( 0.08f, 0, high + 0.76f ) * metre };
				var box = chair.AddComponent<BoxCollider>();
				(box.IsTrigger, box.Center, box.Scale) = (true, new Vector3( 0, 0, 0.62f ) * metre, new Vector3( 0.85f, 0.8f, 1.2f ) * metre);
				var seat = chair.AddComponent<ShuttleSeat>();
				(seat.Number, seat.SeatPosition, seat.EyePosition, seat.ExitPoints) = (number, place, eyes, new[] { exit });
				(seat.TooltipTitle, seat.TooltipIcon, seat.AllowWeapons) = (title, icon, false);
				seat.Aisle = ShuttleSource.At( aisle.X, aisle.Y, aisle.Z ).Position;
				// The nose of it is where the pilots look
				if ( ahead )
					(seat.PitchRange, seat.YawRange) = (new Vector2( -75, 70 ), new Vector2( -150, 150 ));
			}

			void Door( string name, Transform at, bool outer, bool open )
			{
				var go = new GameObject( root, true, name ) { LocalTransform = at };
				var door = go.AddComponent<ShuttleDoor>();
				(door.Outer, door.StaysOpen) = (outer, open);
				if ( !outer )
					return;
				// All of the way through, so that there's something to press once it's out of the way
				var box = go.AddComponent<BoxCollider>();
				(box.IsTrigger, box.Center, box.Scale) = (true, new Vector3( 0, 0, 1.15f ) * Space.Metre, new Vector3( 0.35f, 1.4f, 2.3f ) * Space.Metre);
			}
		}

		return builder.Create();
	}
}
