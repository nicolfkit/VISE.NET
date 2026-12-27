// Converted from VISE 2b9fe256 wardrobe_logic.hpp MetaPed category tables (letilav0, MIT).
namespace ViseMenu.Pages.Wardrobe;

internal static class MetaPed
{
    internal static void Own(int cat, List<uint> output)
    {
        void add_triplet(uint base_h, uint alt_h, uint proxy_h) {
            void push_unique(uint h) { if (h != 0 && !output.Contains(h)) output.Add(h); }
            push_unique(base_h);
            push_unique(alt_h);
            push_unique(proxy_h);
        }
        void add_top_group() {
            add_triplet(0xB7174333, 0x2530336D, 0x1D36A415); // tshirts
            add_triplet(0x3F50F104, 0xCDC8E407, 0xC18815D6); // tanktops
            add_triplet(0x1B3E549C, 0xD0C4E8D3, 0xC4F25EB5); // shirts
            add_triplet(0x690FFEE0, 0x2CAA4535, 0x332E92D8); // sweatshirts
            add_triplet(0x70D4BE6A, 0x0818A780, 0x7C3C43E7); // hoodies
            add_triplet(0xE067789F, 0xF6DA9DB6, 0x98647411); // dress
            add_triplet(0x1FA32872, 0x12E116B2, 0xDBF778A1); // swimsuit
            add_triplet(0x596DBAB8, 0xF6D4976D, 0);          // costume / cycling
        }
        void add_legs_group() {
            add_triplet(0x1D4C528A, 0xC9A23663, 0xAED56539); // pants
            add_triplet(0x917311A8, 0x49C12CE0, 0xF5D208E9); // shorts
            add_triplet(0xA0E3AB7F, 0xDAB87ACE, 0xFC364CF7); // skirts
            add_triplet(0x768BC00A, 0x3E3E663E, 0xC78A7E1B); // undies
            add_triplet(0xE067789F, 0xF6DA9DB6, 0x98647411); // dress
            add_triplet(0x1FA32872, 0x12E116B2, 0xDBF778A1); // swimsuit
            add_triplet(0x596DBAB8, 0xF6D4976D, 0);          // costume / cycling
        }
        void add_bra_group() {
            add_triplet(0xA997270C, 0x05028601, 0xF8B760F6); // bras
            add_triplet(0xB26E035D, 0x156C4292, 0x8BE5B104); // lingerie
        }
        switch (cat) {
            case 0: case 1: case 2: case 3: add_top_group(); break;
            case 4:
                add_triplet(0xB82D0DBA, 0xAD664D61, 0x53D302D9); // jackets
                add_triplet(0xE06D30CE, 0xECE2D351, 0x9DEBFCC2); // coats
                break;
            case 5:
                add_triplet(0x485EE834, 0x52B16A2E, 0x995B4F19); // vests
                add_triplet(0xAC641C9A, 0x69BE105F, 0x58FED40C); // gilets
                break;
            case 6: add_bra_group(); add_top_group(); break;
            case 7: add_top_group(); add_legs_group(); add_bra_group(); break;
            case 8: case 9: add_top_group(); add_legs_group(); break;
            case 10: case 11: case 12: case 13: case 14: add_legs_group(); break;
            case 15:
                add_triplet(0xD7C6BADD, 0xC694E875, 0xF861E7CA); // shoes
                add_triplet(0x777EC6EF, 0x2393DFC8, 0xABDEF141); // boots
                break;
            case 16: add_triplet(0x7B420F92, 0x0F8C1911, 0x6034E61E); break; // socks
            case 17: add_triplet(0x9925C067, 0x1D79B81C, 0xF9C3EB12); break; // hats
            case 18: add_triplet(0x119F1244, 0xFC12C26E, 0x6AA98185); break; // helmets
            case 19:
                add_triplet(0x7505EF42, 0xAD29236E, 0xD06BD5B2); // masks
                add_triplet(0xB8F8D0AE, 0x2406AF37, 0x5519B61A); // bandanas
                break;
            case 20:
                add_triplet(0xD49A5421, 0xBE054C73, 0x1C1DD8CE); // shades
                add_triplet(0x7A4CDFC3, 0xBD36AE49, 0x3599A872); // goggles
                break;
            case 21: add_triplet(0xBCC9A791, 0xC721C2AB, 0x29972BF5); break; // headphones
            case 22:
                add_triplet(0x284F1925, 0xC9789984, 0x357638EA); // necklaces
                add_triplet(0x5FC29285, 0xFE75E818, 0xE55253E8); // neckwear
                break;
            case 23: add_triplet(0x7FE84E9E, 0xFA35111F, 0x5B72184A); break; // watches
            case 24: add_triplet(0xE42FA6F7, 0, 0); break;                   // bracelets
            case 25: add_triplet(0x7939AA29, 0x804BC50D, 0x7B434C9A); break; // rings
            case 26: add_triplet(0xEABE0032, 0xBF41715D, 0x8947A41C); break; // gloves
            case 27:
                add_triplet(0xA0D27180, 0x874E227F, 0x1C25FCFF); // backpacks
                add_triplet(0x8D150D40, 0xB699A081, 0x5FA93914); // handbags
                add_triplet(0xB57E3AA1, 0x9B20585A, 0x6A3525F3); // dufflebags
                add_triplet(0xBC87A0F7, 0xF8F6EA7D, 0xB6AA477F); // slings
                add_triplet(0x36F78B53, 0x198C9A6E, 0xBB96160D); // bagstraps
                break;
            case 28:
                add_triplet(0xF8BB65BE, 0xD61925EE, 0x67C09EC8); // armortorso
                add_triplet(0x23858DCE, 0xDF42DDF8, 0x12805080); // armorarm
                add_triplet(0x8E88BCDE, 0xF31023B4, 0xD8814344); // armorleg
                break;
            case 29:
                add_top_group();
                add_legs_group();
                add_bra_group();
                add_triplet(0xB82D0DBA, 0xAD664D61, 0x53D302D9); // jackets
                add_triplet(0xE06D30CE, 0xECE2D351, 0x9DEBFCC2); // coats
                add_triplet(0x485EE834, 0x52B16A2E, 0x995B4F19); // vests
                break;
            case 39: add_triplet(0x1B2AE76C, 0x0F334493, 0x4835F342); break; // piercings
            default: break;
        }
    }

    internal static void Others(int cat, List<uint> output)
    {
        void add_triplet(uint base_h, uint alt_h, uint proxy_h) {
            void push_unique(uint h) { if (h != 0 && !output.Contains(h)) output.Add(h); }
            push_unique(base_h);
            push_unique(alt_h);
            push_unique(proxy_h);
        }
        void add_tshirts_tanks() {
            add_triplet(0xB7174333, 0x2530336D, 0x1D36A415); // tshirts
            add_triplet(0x3F50F104, 0xCDC8E407, 0xC18815D6); // tanktops
        }
        void add_shirts() {
            add_triplet(0x1B3E549C, 0xD0C4E8D3, 0xC4F25EB5); // shirts
        }
        void add_sweatshirts() {
            add_triplet(0x690FFEE0, 0x2CAA4535, 0x332E92D8); // sweatshirts
        }
        void add_hoodies() {
            add_triplet(0x70D4BE6A, 0x0818A780, 0x7C3C43E7); // hoodies
        }
        void add_dress() {
            add_triplet(0xE067789F, 0xF6DA9DB6, 0x98647411); // dress
        }
        void add_swimsuit() {
            add_triplet(0x1FA32872, 0x12E116B2, 0xDBF778A1); // swimsuit
        }
        void add_costume() {
            add_triplet(0x596DBAB8, 0xF6D4976D, 0);          // costume / cycling
        }
        void add_pants() {
            add_triplet(0x1D4C528A, 0xC9A23663, 0xAED56539); // pants
        }
        void add_shorts() {
            add_triplet(0x917311A8, 0x49C12CE0, 0xF5D208E9); // shorts
        }
        void add_skirts() {
            add_triplet(0xA0E3AB7F, 0xDAB87ACE, 0xFC364CF7); // skirts
        }
        void add_bras() {
            add_triplet(0xA997270C, 0x05028601, 0xF8B760F6); // bras
            add_triplet(0xB26E035D, 0x156C4292, 0x8BE5B104); // lingerie
        }
        switch (cat) {
            case 0: // T-Shirts & Tops
                add_shirts(); add_sweatshirts(); add_hoodies(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 1: // Shirts
                add_tshirts_tanks(); add_sweatshirts(); add_hoodies(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 2: // Sweatshirts
                add_tshirts_tanks(); add_shirts(); add_hoodies(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 3: // Hoodies
                add_tshirts_tanks(); add_shirts(); add_sweatshirts(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 6: // Bras & Bikini Tops
                add_tshirts_tanks(); add_shirts(); add_sweatshirts(); add_hoodies(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 7: // Bodysuits & Swimsuits
                add_tshirts_tanks(); add_shirts(); add_sweatshirts(); add_hoodies(); add_dress(); add_costume();
                add_pants(); add_shorts(); add_skirts(); add_bras();
                break;
            case 8: // Dresses & Jumpsuits
                add_tshirts_tanks(); add_shirts(); add_sweatshirts(); add_hoodies(); add_swimsuit(); add_costume();
                add_pants(); add_shorts(); add_skirts();
                break;
            case 9: // Coveralls & Unitards
                add_tshirts_tanks(); add_shirts(); add_sweatshirts(); add_hoodies(); add_dress(); add_swimsuit();
                add_pants(); add_shorts(); add_skirts();
                break;
            case 10: // Pants
                add_shorts(); add_skirts(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 11: // Shorts
                add_pants(); add_skirts(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 12: // Skirts
                add_pants(); add_shorts(); add_dress(); add_swimsuit(); add_costume();
                break;
            case 13: // Bikini Bottoms & Leggings
            case 14: // Leggings
                add_pants(); add_shorts(); add_skirts(); add_dress(); add_swimsuit(); add_costume();
                break;
            default:
                break;
        }
    }
}
