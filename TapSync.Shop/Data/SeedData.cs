namespace TapSync.Shop.Data;

/// <summary>The starting catalog: TapSync-branded readers, encoders and credentials.</summary>
public static class SeedData
{
    public static void Seed(ShopDbContext db)
    {
        if (db.Products.Any()) return;

        db.Products.AddRange(
            new Product
            {
                Slug = "gate-reader", Name = "TapSync Gate Reader", Category = Categories.Readers,
                Summary = "Plug-and-play USB-C reader for entry gates and check-in desks.",
                Description = "The reader most events start with. Mount it on a turnstile, a table or a pole, plug it into the laptop running TapSync, and it's ready. A bright LED ring and a short beep tell guests and staff straight away whether a tap was accepted.",
                PriceCents = 8900, Image = "gate-reader.svg", Badge = "Best seller", IsFeatured = true,
                Specs = "13.56 MHz, ISO/IEC 14443 A/B\nReads MIFARE Classic, MIFARE Ultralight, NTAG21x and DESFire\nUSB-C, powered from the laptop\nRead range up to 5 cm\nRGB LED ring and buzzer\nVESA and pole mounts included",
            },
            new Product
            {
                Slug = "gate-reader-pro", Name = "TapSync Gate Reader Pro", Category = Categories.Readers,
                Summary = "Weatherproof network reader with PoE for outdoor gates.",
                Description = "Built for festival gates and stadium turnstiles. One Ethernet cable brings power and data, and the IP65 housing shrugs off rain and dust. Up to 64 readers can report to one TapSync station.",
                PriceCents = 24900, Image = "gate-reader-pro.svg", IsFeatured = true,
                Specs = "13.56 MHz, ISO/IEC 14443 A/B\nEthernet with Power over Ethernet (802.3af)\nIP65 weatherproof housing\nRead range up to 7 cm\nOperating temperature -20 to 55 °C\nTamper switch",
            },
            new Product
            {
                Slug = "handheld-scanner", Name = "TapSync Handheld Scanner", Category = Categories.Readers,
                Summary = "Bluetooth scanner for roaming staff, VIP areas and roll call.",
                Description = "Let staff check credentials anywhere — at a pop-up VIP entrance, backstage, or at an assembly point during an emergency roll call. Pairs with the TapSync app over Bluetooth and runs a full day on one charge.",
                PriceCents = 15900, Image = "handheld-scanner.svg", Badge = "New",
                Specs = "13.56 MHz NFC\nBluetooth 5.2 Low Energy\n12-hour battery, USB-C charging\nVibration and LED feedback\nWrist strap and belt clip\nDrop-tested to 1.5 m",
            },
            new Product
            {
                Slug = "desk-encoder", Name = "TapSync Desk Encoder", Category = Categories.Encoders,
                Summary = "Write credentials to bands and cards at the registration desk.",
                Description = "The encoder that pairs with the NFC Credentials page in TapSync. Lay a wristband or card on the pad, press Encode, and it's written and verified in under a second.",
                PriceCents = 11900, Image = "desk-encoder.svg", IsFeatured = true,
                Specs = "Reads and writes NTAG21x, MIFARE Ultralight and MIFARE Classic\nWrite and verify in under 1 second\nUSB-C\nNon-slip weighted base\nWorks with TapSync NFC Credentials",
            },
            new Product
            {
                Slug = "bulk-encoder", Name = "TapSync Bulk Encoder", Category = Categories.Encoders,
                Summary = "Card feeder that encodes up to 300 cards an hour.",
                Description = "For large events with thousands of attendees. Load a stack of blank cards, import your attendee list, and the bulk encoder writes, verifies and stacks them in order.",
                PriceCents = 64900, Image = "bulk-encoder.svg",
                Specs = "Up to 300 cards per hour\n100-card input hopper\nAutomatic write verification\nRejects faulty cards to a separate tray\nUSB-C and Ethernet",
            },
            new Product
            {
                Slug = "silicone-wristbands", Name = "Silicone NFC Wristbands", Category = Categories.Wristbands,
                Summary = "Reusable, waterproof bands for multi-day events.",
                Description = "Soft, stretchy and waterproof, so guests can wear them all weekend — even in the pool. Available in five colours to match attendee categories.",
                PriceCents = 4500, PackSize = "Pack of 50", Image = "silicone-band.svg", Badge = "Popular", IsFeatured = true,
                Specs = "NTAG213 chip, 144 bytes\nWaterproof silicone\nAdult size 202 mm, stretches to fit\nColours: blue, purple, teal, orange, black\nReusable after the event",
            },
            new Product
            {
                Slug = "fabric-wristbands", Name = "Fabric Festival Wristbands", Category = Categories.Wristbands,
                Summary = "Woven bands with a one-way security lock.",
                Description = "The classic festival band. Once the lock is pulled tight it can't be loosened or passed on without cutting it, so a credential stays with the person it was issued to.",
                PriceCents = 7900, PackSize = "Pack of 100", Image = "fabric-band.svg",
                Specs = "NTAG213 chip in a sealed tag\nPolyester weave with one-way plastic lock\nTamper-evident\nCustom printing available on request",
            },
            new Product
            {
                Slug = "tyvek-wristbands", Name = "Single-use NFC Paper Bands", Category = Categories.Wristbands,
                Summary = "Low-cost, tear-resistant bands for one-day events.",
                Description = "Light, comfortable and cheap enough to hand out at the door. Adhesive closure with security cuts makes them tamper-evident.",
                PriceCents = 6500, PackSize = "Pack of 250", Image = "paper-band.svg",
                Specs = "NTAG213 inlay\nTear-resistant synthetic paper\nAdhesive closure with security cuts\nSingle use",
            },
            new Product
            {
                Slug = "pvc-cards", Name = "White PVC NFC Cards", Category = Categories.Cards,
                Summary = "Credit-card size cards for staff, press and badges.",
                Description = "Blank white cards ready to print on any card printer, or to slot into a lanyard badge holder for staff and press.",
                PriceCents = 4900, PackSize = "Pack of 100", Image = "pvc-card.svg", IsFeatured = true,
                Specs = "NTAG215 chip, 504 bytes\nISO CR80 size (85.6 × 54 mm)\nGlossy white PVC, printable\nSlot punch option for lanyards",
            },
            new Product
            {
                Slug = "printed-cards", Name = "Custom-printed NFC Cards", Category = Categories.Cards,
                Summary = "Full-colour cards with your event's branding.",
                Description = "Send us your artwork and we'll print it edge to edge on both sides. Ideal as VIP passes and keepsakes.",
                PriceCents = 18900, PackSize = "Pack of 250", Image = "printed-card.svg",
                Specs = "NTAG215 chip\nFull-colour print on both sides\nMatte or gloss finish\nArtwork proof before printing\nAbout 10 working days",
            },
            new Product
            {
                Slug = "key-fobs", Name = "NFC Key Fobs", Category = Categories.Tags,
                Summary = "Durable fobs for staff keyrings and lockers.",
                Description = "Hard-wearing ABS fobs that clip onto a keyring. Great for permanent staff, crew and venue lockers.",
                PriceCents = 2900, PackSize = "Pack of 25", Image = "key-fob.svg",
                Specs = "NTAG213 chip\nABS plastic, epoxy sealed\nColours: blue, red, yellow, green, black",
            },
            new Product
            {
                Slug = "event-starter-kit", Name = "Event Starter Kit", Category = Categories.Kits,
                Summary = "Everything for an event of up to 200 people.",
                Description = "Two gate readers, a desk encoder and 200 silicone wristbands in a padded carry case. Unbox it, plug in, and run your first event with TapSync.",
                PriceCents = 39900, Image = "starter-kit.svg", Badge = "Save 20%", IsFeatured = true,
                Specs = "2 × TapSync Gate Reader\n1 × TapSync Desk Encoder\n200 × Silicone NFC Wristbands (4 packs)\nPadded carry case\nQuick-start guide",
            });

        db.SaveChanges();
    }
}
