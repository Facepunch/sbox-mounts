using Sandbox;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

public sealed class PickupSpin : Component
{
	[Property] public float Heading { get; set; }
	float angle;
	ModelRenderer display;

	[Property] public int Index { get; set; }
	[Property] public int Slot { get; set; }
	[Property] public int Kind { get; set; }
	[Property] public int Amount { get; set; }
	[Property] public int OwnerRegion { get; set; }
	[Property] public int Order { get; set; }

	internal void Hide()
	{
		if ( display.IsValid() ) display.Enabled = false;
		else if ( GetComponent<ModelRenderer>( true ) is {} model ) model.Enabled = false;
	}

	internal static PickupSpin Attach( GameObject obj, float yaw )
	{
		obj.LocalRotation = Rotation.FromYaw( yaw );
		var item = obj.AddComponent<PickupSpin>();
		item.Heading = yaw;
		return item;
	}

	protected override void OnStart()
	{
		angle = Heading;
		display = GetComponent<ModelRenderer>( true );
	}

	// Windows 408230. Equality at 360 is retained for the next update.
	internal static float Advance( float yaw, double seconds )
	{
		float next = (float)(yaw + seconds * 180);
		return next > 360 ? next - 360 : next;
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor || !display.IsValid() || !display.Enabled ) return;
		angle = Advance( angle, Time.Delta );
		LocalRotation = Rotation.FromYaw( angle );
	}
}

internal sealed partial class LevelData
{
	internal void BuildPickups( GameObject world, int data, PcMeshes meshes, string name, Region[] regions )
	{
		var set = world.AddComponent<PickupSet>();
		set.Level = data;
		if ( data == 8 )
		{
			var human = ReadGroups().Find( x => x.Type == 0x48756d54 ); // HumT, not Humn
			Require( human.Count == 1 && human.Stride == 620 );
			int h = objectOrigin + human.Offset;
			set.TrainRadius = System.BitConverter.Int32BitsToSingle( Big( h + 92 ) ) * TrainRun.Units;
			set.TrainHeight = System.BitConverter.Int32BitsToSingle( Big( h + 104 ) ) * TrainRun.Units;
			Require( Big( h + 100 ) == 0 && set.TrainRadius > 0 && set.TrainHeight > 0 );
		}
		var group = ReadGroups().Find( x => x.Type == Dfob );
		var models = new Dictionary<int, Model>();
		float units = data == 8 ? TrainRun.Units : meshes.Units;
		int count = 0;
		foreach ( var (index, root, shared, yaw) in Details() )
		{
			// JetStation owns the existing per-player receiver.
			if ( data == 14 && index == 19 ) continue;
			int p = objectOrigin + group.Offset + index * group.Stride;
			bool parked = Big( p + 92 ) == 0;
			int owner = Big( objectOrigin + Big( p + (parked ? 96 : 92) ) - 4 );
			Require( (uint)owner < regions.Length && count < 64 );
			// Reactivations prepend in file order. Existing lists follow tag 23.
			int order = -index - 1;
			if ( !parked )
			{
				order = 0;
				int cursor = regions[owner].Value( 23 );
				while ( cursor != p - objectOrigin )
				{
					Require( cursor != 0 && ++order < group.Count );
					cursor = Big( objectOrigin + cursor + 156 );
				}
			}
			if ( !models.TryGetValue( shared, out var model ) )
				models[shared] = model = meshes.BuildModel( $"{name}/detail{shared}", DetailParts( shared ) );
			string label = data is 4 or 5 ? "Echo detail" : data is 25 or 26 or 27 ? "City Dfob" : "Pickup";
			var obj = new GameObject( world, true, $"{label} {index}" );
			obj.LocalPosition = root.Placement * units;
			if ( data == 8 ) obj.LocalScale = Vector3.One * (units / meshes.Units);
			obj.AddComponent<ModelRenderer>().Model = model;
			var item = PickupSpin.Attach( obj, yaw );
			item.Index = index;
			item.Slot = count++;
			item.OwnerRegion = owner;
			item.Order = order;
			item.Kind = Big( p + 132 );
			item.Amount = (int)System.BitConverter.Int32BitsToSingle( Big( p + 136 ) );
			Require( item.Kind is 2 or 3 or 4 or 13 or 14 or 15 or 16 or 17 or 21 ||
				(data == 25 && Big( p + 152 ) != 0 && (index, item.Kind) is (32, 11) or (33, 8)) );
		}
	}
}
