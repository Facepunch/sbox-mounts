namespace ShadowsOfTheEmpire;

// Windows picture IDs are global across DATA banks. These are Sandbox contact
// responses, independent of PC render materials and actor damage receivers.
internal static class PcSurfaces
{
	internal static string Name( int picture, bool floor ) => picture switch
	{
		// White Echo floor. Other uses include vertical trim.
		864 when floor => "dirt",
		47 or 50 or >= 63 and <= 65 or >= 815 and <= 818 => "glass",
		541 or 772 or 773 or 841 or 898 or 1011 or >= 1162 and <= 1166 or 1182 or 1183 => "dirt",
		249 or >= 764 and <= 766 or 775 or 776 or >= 779 and <= 782 or 1107 or 1108 => "wood",
		>= 153 and <= 155 or 158 or 159 or 161 or 163 or 217 or 223 or >= 1001 and <= 1006 or
		1064 or 1065 or 1104 => "fabric",
		156 or 157 or 162 or 214 or 221 or 222 or >= 224 and <= 227 or >= 271 and <= 275 or 821 or
		1046 => "flesh",
		// Panels, gratings, machinery and rusted braces (including sewer 1019).
		>= 1 and <= 7 or >= 11 and <= 18 or >= 21 and <= 25 or 28 or 29 or >= 32 and <= 42 or
		>= 44 and <= 46 or 55 or 56 or >= 58 and <= 61 or >= 70 and <= 72 or 79 or >= 84 and <= 87 or
		90 or >= 102 and <= 104 or 113 or >= 117 and <= 125 or 127 or >= 137 and <= 142 or
		>= 146 and <= 148 or 231 or 232 or 234 or 235 or >= 239 and <= 241 or >= 250 and <= 255 or
		257 or 258 or >= 261 and <= 270 or 283 or 285 or 287 or 288 or 308 or 309 or
		>= 317 and <= 325 or 327 or 328 or 330 or >= 333 and <= 340 or >= 342 and <= 352 or
		>= 356 and <= 360 or >= 362 and <= 364 or >= 366 and <= 386 or 388 or 389 or
		>= 394 and <= 397 or >= 399 and <= 404 or >= 406 and <= 408 or 410 or >= 412 and <= 429 or
		>= 436 and <= 440 or >= 442 and <= 452 or 455 or 457 or 458 or >= 460 and <= 464 or
		>= 466 and <= 471 or >= 473 and <= 491 or 495 or 500 or 501 or >= 544 and <= 550 or
		>= 554 and <= 556 or 559 or 560 or >= 562 and <= 579 or >= 581 and <= 583 or
		>= 586 and <= 591 or 595 or 597 or 598 or 600 or 603 or >= 612 and <= 622 or
		>= 626 and <= 632 or >= 637 and <= 639 or >= 641 and <= 643 or >= 646 and <= 648 or
		696 or 697 or >= 701 and <= 708 or >= 711 and <= 714 or >= 725 and <= 746 or 748 or 752 or
		>= 757 and <= 763 or 767 or >= 794 and <= 805 or 807 or 808 or >= 812 and <= 814 or 819 or
		>= 822 and <= 829 or >= 831 and <= 836 or 840 or 842 or 845 or 846 or >= 852 and <= 857 or
		>= 879 and <= 884 or >= 886 and <= 890 or 895 or 896 or >= 899 and <= 901 or 903 or
		>= 905 and <= 907 or >= 909 and <= 911 or 913 or >= 916 and <= 923 or >= 925 and <= 928 or
		>= 930 and <= 933 or >= 935 and <= 946 or >= 948 and <= 959 or >= 964 and <= 990 or
		>= 992 and <= 997 or 999 or 1000 or 1014 or >= 1019 and <= 1025 or >= 1034 and <= 1037 or
		1039 or 1041 or 1042 or 1044 or 1045 or >= 1075 and <= 1078 or >= 1082 and <= 1084 or 1090 or
		1093 or >= 1096 and <= 1098 or 1102 or 1103 or 1106 or >= 1110 and <= 1113 or 1119 or
		>= 1121 and <= 1124 or 1128 or 1129 or 1145 or 1146 or >= 1148 and <= 1155 or 1160 or 1161 or
		>= 1168 and <= 1171 or >= 1174 and <= 1176 or >= 1184 and <= 1193 or >= 1195 and <= 1204 or
		>= 1206 and <= 1212 or 1214 or 1215 or 1218 or >= 1222 and <= 1224 or >= 1227 and <= 1231 or
		>= 1255 and <= 1258 => "metal",
		// Generic hard impacts for stone. Unidentified and mixed art stays neutral.
		_ => "default"
	};
}
