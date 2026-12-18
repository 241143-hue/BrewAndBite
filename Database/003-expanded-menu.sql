USE BrewAndBiteDB;
GO
SET XACT_ABORT ON;
BEGIN TRAN;

DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock
    @Resource = N'BrewAndBite.CatalogExpansion.1',
    @LockMode = 'Exclusive',
    @LockOwner = 'Transaction';

IF @lockResult < 0
BEGIN
    THROW 51002, 'The menu upgrade could not lock the catalog. Try again.', 1;
END;

IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = N'BrewAndBite.CatalogExpansion.1')
BEGIN
    DECLARE @menu TABLE (
        Category nvarchar(80) NOT NULL,
        Name nvarchar(120) PRIMARY KEY,
        Description nvarchar(1000) NOT NULL,
        Price decimal(12,2) NOT NULL,
        ImageFile varchar(60) NOT NULL
    );

    INSERT @menu (Category, Name, Description, Price, ImageFile) VALUES
        (N'Hot Coffee', N'Americano', N'Double espresso opened up with hot water for a clean, bold cup.', 3.75, 'americano'),
        (N'Hot Coffee', N'Caramel Macchiato', N'Espresso over vanilla-steamed milk with a caramel drizzle.', 5.75, 'caramel-macchiato'),
        (N'Hot Coffee', N'Flat White', N'Double espresso and silky microfoam in a smaller, stronger pour.', 5.25, 'flat-white'),
        (N'Cold Coffee', N'Iced Vanilla Latte', N'Espresso, chilled milk, and vanilla poured over ice.', 5.95, 'iced-vanilla-latte'),
        (N'Cold Coffee', N'Cold Brew', N'Slow-steeped black coffee with a smooth finish and mellow cocoa notes.', 5.50, 'cold-brew'),
        (N'Cold Coffee', N'Caramel Frappé', N'Blended iced coffee with caramel and a swirl of whipped cream.', 6.75, 'caramel-frappe'),
        (N'Tea & Refreshments', N'Spiced Chai', N'Black tea steeped with cinnamon and cardamom, finished with hot milk.', 4.95, 'spiced-chai'),
        (N'Tea & Refreshments', N'Iced Matcha Latte', N'Whisked green tea over cold milk and ice.', 6.25, 'iced-matcha-latte'),
        (N'Tea & Refreshments', N'Peach Iced Tea', N'Chilled black tea with peach and a slice of lemon.', 4.95, 'peach-iced-tea'),
        (N'Desserts', N'Raspberry Cheesecake', N'Creamy baked cheesecake with a biscuit base and raspberry topping.', 6.75, 'raspberry-cheesecake'),
        (N'Desserts', N'Tiramisu', N'Espresso-soaked sponge layered with mascarpone and dusted with cocoa.', 6.95, 'tiramisu'),
        (N'Desserts', N'Dark Chocolate Tart', N'Rich dark chocolate ganache in a crisp, buttery pastry shell.', 6.25, 'dark-chocolate-tart'),
        (N'Bakery', N'Butter Croissant', N'Golden, flaky layers with a soft, buttery center.', 3.95, 'butter-croissant'),
        (N'Bakery', N'Blueberry Muffin', N'Tender vanilla muffin with blueberries and a golden crumb.', 4.25, 'blueberry-muffin'),
        (N'Bakery', N'Walnut Banana Bread', N'A thick slice of banana bread with toasted walnuts.', 4.50, 'walnut-banana-bread'),
        (N'Sandwiches & Snacks', N'Chicken Pesto Wrap', N'Grilled chicken, basil pesto, and greens in a toasted tortilla.', 9.75, 'chicken-pesto-wrap'),
        (N'Sandwiches & Snacks', N'Tomato Mozzarella Toastie', N'Tomato, melted mozzarella, and basil pressed between slices of toasted bread.', 8.75, 'tomato-mozzarella-toastie'),
        (N'Sandwiches & Snacks', N'Parmesan Herb Fries', N'Crisp golden fries tossed with Parmesan and chopped herbs.', 5.75, 'parmesan-herb-fries');

    INSERT dbo.Categories (Name)
    SELECT DISTINCT m.Category
    FROM @menu m
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Categories c WITH (UPDLOCK, HOLDLOCK) WHERE c.Name = m.Category);

    DECLARE @added TABLE (Id int PRIMARY KEY, Name nvarchar(120) NOT NULL);
    INSERT dbo.Products (CategoryId, Name, Description, Price, Stock)
    OUTPUT inserted.Id, inserted.Name INTO @added (Id, Name)
    SELECT c.Id, m.Name, m.Description, m.Price, 40
    FROM @menu m
    JOIN dbo.Categories c ON c.Name = m.Category
    WHERE NOT EXISTS (SELECT 1 FROM dbo.Products p WITH (UPDLOCK, HOLDLOCK) WHERE p.Name = m.Name);

    INSERT dbo.ProductImages (ProductId, Url)
    SELECT a.Id, CONCAT(N'/images/', m.ImageFile, N'.jpg')
    FROM @added a
    JOIN @menu m ON a.Name = m.Name;

    EXEC sys.sp_addextendedproperty @name = N'BrewAndBite.CatalogExpansion.1', @value = 1;
END;

COMMIT;
GO
