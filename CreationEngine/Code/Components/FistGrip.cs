using System.Text.RegularExpressions;

namespace CreationEngine;

/// <summary>
/// Finds where a body that the game's weapons weren't made for would hold one, by how its fingers are posed.
/// </summary>
sealed class FistGrip
{
	/// <summary>
	/// Where the game's own actors have a weapon in their fist: along it, towards the knuckles and away from the palm.
	/// It's measured from the middle of their fingers, and out of how far their knuckles are from their wrist.
	/// </summary>
	static readonly Vector3 Offset = new( 0.05f, -0.17f, 0.08f );

	static readonly Regex HandName = new( @"^(.*[ ._])?(hand[ _]r|r[ _]hand)$", RegexOptions.IgnoreCase );
	static readonly Regex FingerName = new( @"finger_(?<name>index|middle|ring|pinky)_\d|finger(?<number>[1-4])\d?$", RegexOptions.IgnoreCase );
	static readonly string[] FingerOrder = ["index", "middle", "ring", "pinky"];

	readonly BoneCollection.Bone hand;

	/// <summary>The bones of each finger but the thumb, from the index finger on and from the knuckle on.</summary>
	readonly BoneCollection.Bone[][] fingers;

	/// <summary>The bone of the hand itself.</summary>
	public string HandBone => hand.Name;

	FistGrip( BoneCollection.Bone hand, BoneCollection.Bone[][] fingers )
	{
		this.hand = hand;
		this.fingers = fingers;
	}

	/// <summary>The grip of a body's right hand, or null if it doesn't have the fingers for one.</summary>
	public static FistGrip Find( Model model )
	{
		if ( model is null || model.IsError )
			return null;
		var hand = model.Bones.AllBones.FirstOrDefault( x => HandName.IsMatch( x.Name ) );
		if ( hand is null )
			return null;

		var fingers = model.Bones.AllBones.Where( x => IsBelow( x, hand ) )
			.Select( x => (Bone: x, Match: FingerName.Match( x.Name )) ).Where( x => x.Match.Success )
			.GroupBy( x => OrderOf( x.Match ) ).OrderBy( x => x.Key )
			.Select( x => x.Select( y => y.Bone ).OrderBy( DepthOf ).ToArray() ).ToArray();
		return fingers.Length >= 2 ? new FistGrip( hand, fingers ) : null;
	}

	static int OrderOf( Match finger ) => finger.Groups["number"].Success
		? int.Parse( finger.Groups["number"].Value ) - 1
		: Array.IndexOf( FingerOrder, finger.Groups["name"].Value.ToLowerInvariant() );

	static bool IsBelow( BoneCollection.Bone bone, BoneCollection.Bone ancestor )
	{
		for ( var parent = bone.Parent; parent is not null; parent = parent.Parent )
		{
			if ( parent.Index == ancestor.Index )
				return true;
		}
		return false;
	}

	static int DepthOf( BoneCollection.Bone bone ) => bone.Parent is null ? 0 : DepthOf( bone.Parent ) + 1;

	/// <summary>Where a weapon is held, whose blade points forward and whose edge is to its sides, or null if it's not known.</summary>
	public Transform? Find( SkinnedModelRenderer renderer )
	{
		if ( !renderer.TryGetBoneTransform( hand, out var wrist ) )
			return null;

		Vector3 middle = default, knuckles = default, first = default, last = default;
		for ( int i = 0; i < fingers.Length; i++ )
		{
			Vector3 center = default;
			for ( int j = 0; j < fingers[i].Length; j++ )
			{
				if ( !renderer.TryGetBoneTransform( fingers[i][j], out var bone ) )
					return null;
				center += bone.Position / fingers[i].Length;
				if ( j == 0 ) knuckles += bone.Position / fingers.Length;
			}
			middle += center / fingers.Length;
			if ( i == 0 ) first = center;
			last = center;
		}

		var along = (first - last).Normal;
		var palm = knuckles - wrist.Position;
		var ahead = (palm - along * Vector3.Dot( palm, along )).Normal;
		if ( along.IsNearlyZero() || ahead.IsNearlyZero() )
			return null;

		var up = Vector3.Cross( along, ahead );
		return new Transform( middle + (along * Offset.x + ahead * Offset.y + up * Offset.z) * palm.Length, Rotation.LookAt( along, up ) );
	}
}
