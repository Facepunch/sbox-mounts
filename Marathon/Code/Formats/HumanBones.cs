namespace Marathon.Formats;

/// <summary>
/// The bones every humanoid in the game shares, robot or runner, known by the hash of their name. The hashes can't be
/// turned back into the game's own names, so these say what each one is, in the way Source models do: add-ons that put a
/// model on the player look for exactly such names.
/// </summary>
internal static class HumanBones
{
	public const uint Pelvis = 0x6EBAC0C7, Chest = 0xA2A652A3, Head = 0x40D6927E,
		LeftUpperArm = 0xA22B23D1, LeftForearm = 0x04157A89, LeftHand = 0x67CB838C, LeftGrip = 0xCAA7BCC3,
		RightUpperArm = 0x505F0217, RightForearm = 0xCD1D78A3, RightHand = 0xEA6B9DDE, RightGrip = 0xEF4BAB19,
		LeftThigh = 0x09AF5D69, LeftCalf = 0x1B4DB135, LeftFoot = 0x5D508B0F, LeftToe = 0x3AE77E9D,
		RightThigh = 0x8CD20F9F, RightCalf = 0x3F4AD48B, RightFoot = 0x5DE0B9B9, RightToe = 0x3284136B,
		Neck = 0x10BB4E0D, Waist = 0xA2A652A2;

	static readonly Dictionary<uint, string> Names = new()
	{
		[Pelvis] = "Pelvis",
		[0xA2A652A1] = "Spine",
		[Waist] = "Spine1",
		[Chest] = "Spine2",
		[Neck] = "Neck1",
		[Head] = "Head1",
		[0x3A2D8E03] = "L_Clavicle",
		[LeftUpperArm] = "L_UpperArm",
		[LeftForearm] = "L_Forearm",
		[LeftHand] = "L_Hand",
		[0x1664D7A9] = "R_Clavicle",
		[RightUpperArm] = "R_UpperArm",
		[RightForearm] = "R_Forearm",
		[RightHand] = "R_Hand",
		[LeftThigh] = "L_Thigh",
		[LeftCalf] = "L_Calf",
		[LeftFoot] = "L_Foot",
		[LeftToe] = "L_Toe0",
		[RightThigh] = "R_Thigh",
		[RightCalf] = "R_Calf",
		[RightFoot] = "R_Foot",
		[RightToe] = "R_Toe0",
		// Fingers: thumb 0, index 1, middle 2, ring 3, little 4, each followed by its joint.
		[0xFDB26189] = "L_Finger0",
		[0xFDB2618A] = "L_Finger01",
		[0xFDB2618B] = "L_Finger02",
		[0x0FAB2B51] = "L_Finger1",
		[0x0FAB2B52] = "L_Finger11",
		[0x0FAB2B53] = "L_Finger12",
		[0x9B74FBB0] = "L_Finger2",
		[0x9B74FBB3] = "L_Finger21",
		[0x9B74FBB2] = "L_Finger22",
		[0x9A853AD1] = "L_Finger3",
		[0x9A853AD2] = "L_Finger31",
		[0x9A853AD3] = "L_Finger32",
		[0x7B86173C] = "L_Finger4",
		[0x7B86173F] = "L_Finger41",
		[0x7B86173E] = "L_Finger42",
		[0x92403903] = "R_Finger0",
		[0x92403900] = "R_Finger01",
		[0x92403901] = "R_Finger02",
		[0xF1C7B263] = "R_Finger1",
		[0xF1C7B260] = "R_Finger11",
		[0xF1C7B261] = "R_Finger12",
		[0x96A11D62] = "R_Finger2",
		[0x96A11D61] = "R_Finger21",
		[0x96A11D60] = "R_Finger22",
		[0x0E34902F] = "R_Finger3",
		[0x0E34902C] = "R_Finger31",
		[0x0E34902D] = "R_Finger32",
		[0x1F2F2FC2] = "R_Finger4",
		[0x1F2F2FC1] = "R_Finger41",
		[0x1F2F2FC0] = "R_Finger42",
	};

	public static string Name( uint hash ) => Names.TryGetValue( hash, out var name ) ? $"ValveBiped.Bip01_{name}" : null;
}
