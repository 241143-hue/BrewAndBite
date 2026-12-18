USE BrewAndBiteDB;
GO
SET XACT_ABORT ON;
BEGIN TRAN;
IF NOT EXISTS(SELECT 1 FROM Roles) INSERT Roles VALUES(1,'Admin'),(2,'Staff'),(3,'Customer');
IF NOT EXISTS(SELECT 1 FROM CafeSettings) INSERT CafeSettings VALUES(1,N'Brew & Bite',N'',N'',N'',8.00,8,N'');
IF NOT EXISTS(SELECT 1 FROM Categories)
BEGIN
 INSERT Categories(Name) VALUES(N'Hot Coffee'),(N'Cold Coffee'),(N'Tea & Refreshments'),(N'Desserts'),(N'Bakery'),(N'Sandwiches & Snacks');
 INSERT Products(CategoryId,Name,Description,Price,Stock,Featured)
 SELECT c.Id,v.Name,v.Description,v.Price,40,v.Featured
 FROM (VALUES
 (N'Hot Coffee',N'Hazelnut Latte',N'Silky espresso, toasted hazelnut and steamed milk.',5.50,1),
 (N'Cold Coffee',N'Iced Mocha',N'Espresso and dark chocolate poured over ice.',6.25,1),
 (N'Hot Coffee',N'Cappuccino',N'Double espresso under a crown of velvety foam.',4.75,0),
 (N'Desserts',N'Fudge Brownie',N'Dense dark chocolate brownie with a delicate crackled top.',4.50,1),
 (N'Bakery',N'Cinnamon Roll',N'A buttery cinnamon swirl finished with vanilla glaze.',4.95,0),
 (N'Sandwiches & Snacks',N'Chicken Panini',N'Grilled chicken, melted cheese and greens on pressed bread.',9.50,0),
 (N'Tea & Refreshments',N'Fresh Mint Lemonade',N'Fresh lemon and mint served sparkling over ice.',4.75,0)
 ) v(Category,Name,Description,Price,Featured) JOIN Categories c ON c.Name=v.Category;
 INSERT ProductImages(ProductId,Url) SELECT p.Id, CONCAT(N'/images/',v.ImageFile,N'.jpg') FROM (VALUES
 (N'Hazelnut Latte',N'latte'),(N'Iced Mocha',N'mocha'),(N'Cappuccino',N'cappuccino'),(N'Fudge Brownie',N'brownie'),(N'Cinnamon Roll',N'roll'),(N'Chicken Panini',N'panini'),(N'Fresh Mint Lemonade',N'lemonade')
 ) v(Name,ImageFile) JOIN Products p ON p.Name=v.Name;
END;
COMMIT;
GO
