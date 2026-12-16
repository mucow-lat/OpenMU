// <copyright file="ShowShopItemListExtendedPlugIn.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameServer.RemoteView.PlayerShop;

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using MUnique.OpenMU.DataModel.Entities;
using MUnique.OpenMU.GameLogic;
using MUnique.OpenMU.GameLogic.PlayerShopCurrencies;
using MUnique.OpenMU.GameLogic.Views;
using MUnique.OpenMU.GameLogic.Views.PlayerShop;
using MUnique.OpenMU.Network;
using MUnique.OpenMU.Network.Packets.ServerToClient;
using MUnique.OpenMU.Network.PlugIns;
using MUnique.OpenMU.PlugIns;

/// <summary>
/// The extended implementation of the <see cref="IShowShopItemListPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowShopItemListExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowShopItemListExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D64E9027-4801-46EE-9FD0-2FC66C33FE32")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowShopItemListExtendedPlugIn : IShowShopItemListPlugIn
{
    /// <summary>
    /// The size of an entry about the second kind of items of a price: slot, <c>PriceItemType</c> and amount.
    /// </summary>
    private const int SecondItemSize = 5;

    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShowShopItemListExtendedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public ShowShopItemListExtendedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc/>
    /// <remarks>
    /// Maybe cache the result, because a lot of players could request the same list. However, this isn't critical.
    /// After the items follow the second kinds of items of combined prices, until the end of the packet,
    /// <see cref="SecondItemSize"/> bytes each.
    /// </remarks>
    public async ValueTask ShowShopItemListAsync(Player requestedPlayer, bool isUpdate)
    {
        var connection = this._player.Connection;
        if (connection is null || requestedPlayer.ShopStorage is null || requestedPlayer.SelectedCharacter is null)
        {
            return;
        }

        var itemSerializer = this._player.ItemSerializer;
        var playerId = requestedPlayer.GetId(this._player);

        // Items with prices in currencies which aren't enabled (anymore) can't be bought, so they're hidden.
        // Items without a price aren't offered, unless they're open to offers: these are sent with a price of 0.
        var items = requestedPlayer.ShopStorage.Items
            .Where(item => item.GetStorePrice() is { } price ? ShopPrices.IsAllowed(this._player.GameContext, price) : item.IsOpenToOffers())
            .ToList();
        int Write()
        {
            var size = PlayerShopItemListExtendedRef.GetRequiredSize(items.Count, PlayerShopItemExtendedRef.GetRequiredSize(itemSerializer.NeededSpace))
                + (items.Count * SecondItemSize);
            var span = connection.Output.GetSpan(size)[..size];
            _ = new PlayerShopItemListExtendedRef(span)
            {
                Action = isUpdate
                    ? PlayerShopItemListExtended.ActionKind.UpdateAfterItemChange
                    : PlayerShopItemListExtended.ActionKind.ByRequest,
                ItemCount = (byte)items.Count,
                PlayerId = playerId,
                PlayerName = requestedPlayer.SelectedCharacter.Name,
                ShopName = requestedPlayer.SelectedCharacter.StoreName,
            };

            int headerSize = PlayerShopItemListExtendedRef.GetRequiredSize(0, 0);
            int actualSize = headerSize;
            int i = 0;
            foreach (var item in items)
            {
                var itemBlock = new PlayerShopItemExtendedRef(span[actualSize..]);
                itemBlock.ItemSlot = item.ItemSlot;
                SetPrice(ref itemBlock, item);
                var itemSize = itemSerializer.SerializeItem(itemBlock.ItemData, item);
                actualSize += PlayerShopItemExtendedRef.GetRequiredSize(itemSize);
                i++;
            }

            foreach (var item in items)
            {
                if (item.GetStorePrice() is { } price && PlayerShopPriceEncoding.EncodeSecond(price) is { } second)
                {
                    span[actualSize] = item.ItemSlot;
                    BinaryPrimitives.WriteUInt16LittleEndian(span[(actualSize + 1)..], second.PriceItemType);
                    BinaryPrimitives.WriteUInt16LittleEndian(span[(actualSize + 3)..], second.RequiredItemAmount);
                    actualSize += SecondItemSize;
                }
            }

            span.Slice(0, actualSize).SetPacketSize();
            return actualSize;
        }

        await connection.SendAsync(Write).ConfigureAwait(false);
    }

    private static void SetPrice(ref PlayerShopItemExtendedRef itemBlock, Item item)
    {
        var (moneyPrice, priceItemType, requiredItemAmount) = PlayerShopPriceEncoding.Encode(item.GetStorePrice() ?? new ShopPrice(0));
        itemBlock.MoneyPrice = moneyPrice;
        itemBlock.PriceItemType = priceItemType;
        itemBlock.RequiredItemAmount = requiredItemAmount;
    }
}
