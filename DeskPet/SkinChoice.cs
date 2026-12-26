namespace DeskPet;

/// <summary>
/// 控制面板"形象"列表里的一行：内置形象，或者 packs 里一个能用的包。
/// 只放显示用的东西（名字、版本、从哪儿来的、小头像），读图的活都交给 SpriteAssets。
/// </summary>
internal sealed record SkinChoice(string Id, string Name, string Version, string Source, Image? Thumb);
