using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.TokenizableStrings;
using xTile.Tiles;

namespace BulkMuseumDonations
{
    internal sealed class ModEntry : Mod
    {
        internal static IModHelper ModHelper { get; set; } = null!;
        internal static IMonitor ModMonitor { get; set; } = null!;
        
        internal static List<Vector2>? CachedMuseumSlots;

        public override void Entry(IModHelper helper)
        {
            ModHelper = helper;
            ModMonitor = Monitor;

            Helper.Events.Input.ButtonPressed += OnButtonPressed;
            Helper.Events.Content.AssetsInvalidated += OnAssetsInvalidated;
            Helper.Events.Content.AssetRequested += OnAssetRequested;
            
            GameLocation.RegisterTileAction($"{ModManifest.UniqueID}", BulkDonate);
        }

        private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
        {
            if (e.NameWithoutLocale.IsEquivalentTo("Maps/ArchaeologyHouse"))
            {
                e.Edit(m =>
                {
                    var map = m.AsMap().Data;
                    var front2 = map.GetLayer("Front2");
                    var tile = new StaticTile(
                        layer: front2,
                        tileSheet: map.GetTileSheet("untitled tile sheet"),
                        tileIndex: 1919,
                        blendMode: BlendMode.Alpha
                    );
                    front2.Tiles[7, 8] = tile;
                    var buildings = map.GetLayer("Buildings");
                    buildings.Tiles[7, 8].Properties["Action"] = $"{ModManifest.UniqueID}";
                    buildings.Tiles[7, 9].Properties["Action"] = $"{ModManifest.UniqueID}";
                }, AssetEditPriority.Late);
            }
        }

        private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
        {
            if (!Context.IsWorldReady)
                return;
        }

        public bool CanItemBeBulkDonated(Item item)
        {
            if (item.modData.TryGetValue($"{ModManifest.UniqueID}_BulkDonations", out var value) &&
                value == "true") return true;
            
            var inv = Game1.player.team.GetOrCreateGlobalInventory($"{ModManifest.UniqueID}_BulkDonations");
            
            if (EmptyMuseumSlots() - inv.CountItemStacks() <= 0) return false;
            
            var museum = (Game1.RequireLocation("ArchaeologyHouse") as LibraryMuseum)!;
            return museum.isItemSuitableForDonation(item) && !inv.ContainsId(item.QualifiedItemId);
        }

        public bool BulkDonate(GameLocation gameLocation, string[] strings, Farmer arg3, Point arg4)
        {
            if (gameLocation is not LibraryMuseum museum) return false;
            
            if (!museum.doesFarmerHaveAnythingToDonate(Game1.player))
            {
                return false;
            }
            
            if (museum.mutex.IsLocked()) return false;

            museum.mutex.RequestLock(delegate
            {
                {
                    Game1.activeClickableMenu = new BigItemGrabMenu(
                        inventory: Game1.player.team.GetOrCreateGlobalInventory(
                            $"{ModManifest.UniqueID}_BulkDonations"),
                        reverseGrab: true,
                        showReceivingMenu: true,
                        highlightFunction: CanItemBeBulkDonated,
                        behaviorOnItemSelectFunction: TakeOnlyOne,
                        message: "Bulk Donate",
                        behaviorOnItemGrab: null,
                        snapToBottom: false,
                        canBeExitedWithKey: true,
                        playRightClickSound: true,
                        allowRightClick: true,
                        showOrganizeButton: false,
                        source: 0,
                        sourceItem: null,
                        whichSpecialButton: -1,
                        context: this,
                        allowExitWithHeldItem: true)
                    {
                        exitFunction = SendItemsToMuseum
                    };
                }
            });
            return true;
        }

        public void SendItemsToMuseum()
        {
            foreach (var playerItem in Game1.player.Items)
            {
                playerItem?.modData.Remove($"{ModManifest.UniqueID}_BulkDonations");
            }
            
            var museum = (Game1.RequireLocation("ArchaeologyHouse") as LibraryMuseum)!;
            var inv = Game1.player.team.GetOrCreateGlobalInventory($"{ModManifest.UniqueID}_BulkDonations");
            if (inv.CountItemStacks() == 0)
            {
                museum.mutex.ReleaseLock();
                return;
            }

            CachedMuseumSlots = null;
            
            int rewardsCount = museum.getRewardsForPlayer(Game1.player).Count;
            var itemQueue = new Queue<Item>(inv.Items.Where(i => i is not null));
            var museumSlots = GetValidDonationSpots();
            foreach (var slot in museumSlots)
            {
                if (!itemQueue.Any()) break;
                var item = itemQueue.Dequeue();
                museum.museumPieces.TryAdd(slot, item.ItemId);
                Game1.player.completeQuest("24");
                int pieces = museum.museumPieces.Length;
                if (pieces >= LibraryMuseum.totalArtifacts) Game1.multiplayer.globalChatInfoMessage("MuseumComplete", Game1.player.farmName.Value);
                else if (pieces >= 40) Game1.multiplayer.globalChatInfoMessage("Museum40", Game1.player.farmName.Value);
                else Game1.multiplayer.globalChatInfoMessage("donation", Game1.player.Name, TokenStringBuilder.ItemNameFor(item));
            }

            Game1.playSound("stoneStep");
            if (museum.getRewardsForPlayer(Game1.player).Count > rewardsCount)
            {
                Game1.playSound("reward");
            }
            else Game1.playSound("newArtifact");
            Game1.stats.checkForArchaeologyAchievements();
            inv.Clear();
            museum.mutex.ReleaseLock();
        }

        public List<Vector2> GetValidDonationSpots()
        {
            if (CachedMuseumSlots is null)
            {
                var museum = (Game1.RequireLocation("ArchaeologyHouse") as LibraryMuseum)!;
                var validSpots = new List<Vector2>();
                for (int x = 0; x < museum.Map.DisplayWidth / Game1.tileSize; x++)
                {
                    for (int y = 0; y < museum.Map.DisplayHeight / Game1.tileSize; y++)
                    {
                        if (museum.isTileSuitableForMuseumPiece(x, y))
                            validSpots.Add(new Vector2(x, y));
                    }
                }
                CachedMuseumSlots = validSpots;
            }

            return CachedMuseumSlots;
        }

        public int EmptyMuseumSlots()
        {
            int emptySlots;
            if (CachedMuseumSlots is not null) emptySlots = CachedMuseumSlots.Count;
            else
            {
                var slots = GetValidDonationSpots();
                emptySlots = slots.Count;
            }
            
            return emptySlots;
        }

        public void TakeOnlyOne(Item item, Farmer who)
        {
            var inv = Game1.player.team.GetOrCreateGlobalInventory($"{ModManifest.UniqueID}_BulkDonations");
            inv.RemoveEmptySlots();
            
            var menu = Game1.activeClickableMenu as ItemGrabMenu;
            menu!.heldItem = menu.heldItem.ConsumeStack(1);
            var copy = item.getOne();
            copy.modData[$"{ModManifest.UniqueID}_BulkDonations"] = "true";
            inv.Add(copy);

            if (menu.heldItem is not null)
            {
                who.addItemToInventory(menu.heldItem);
                menu.heldItem = null;
            }
        }
        
        private void OnAssetsInvalidated(object? sender, AssetsInvalidatedEventArgs e)
        {
            if (e.NamesWithoutLocale.Any(ass => ass.IsEquivalentTo("Maps/ArchaeologyHouse")))
                CachedMuseumSlots = null;
        }
    }
}