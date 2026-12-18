IF DB_ID(N'BrewAndBiteDB') IS NULL CREATE DATABASE BrewAndBiteDB;
GO
USE BrewAndBiteDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET XACT_ABORT ON;
BEGIN TRAN;
IF OBJECT_ID('dbo.Users') IS NULL
BEGIN
CREATE TABLE Users(Id int IDENTITY PRIMARY KEY, FirebaseUid nvarchar(128) UNIQUE NOT NULL, Email nvarchar(320) NOT NULL, Enabled bit NOT NULL DEFAULT 1, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE TABLE Roles(Id tinyint PRIMARY KEY, Name varchar(20) UNIQUE NOT NULL);
CREATE TABLE UserRoles(UserId int NOT NULL REFERENCES Users(Id), RoleId tinyint NOT NULL REFERENCES Roles(Id), PRIMARY KEY(UserId,RoleId));
CREATE TABLE CustomerProfiles(UserId int PRIMARY KEY REFERENCES Users(Id), Name nvarchar(100) NOT NULL, Phone nvarchar(30) NOT NULL DEFAULT '');
CREATE TABLE Categories(Id int IDENTITY PRIMARY KEY, Name nvarchar(80) UNIQUE NOT NULL);
CREATE TABLE Products(Id int IDENTITY PRIMARY KEY, CategoryId int NOT NULL REFERENCES Categories(Id), Name nvarchar(120) NOT NULL, Description nvarchar(1000) NOT NULL, Price decimal(12,2) NOT NULL CHECK(Price >= 0.50), Stock int NOT NULL CHECK(Stock BETWEEN 0 AND 1000000), Available bit NOT NULL DEFAULT 1, Featured bit NOT NULL DEFAULT 0, Archived bit NOT NULL DEFAULT 0, UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE INDEX IX_Products_Category ON Products(CategoryId,Archived);
CREATE TABLE ProductImages(ProductId int PRIMARY KEY REFERENCES Products(Id), Url nvarchar(400) NOT NULL);
CREATE TABLE Carts(Id int IDENTITY PRIMARY KEY, UserId int UNIQUE NOT NULL REFERENCES Users(Id), CouponCode nvarchar(30) NULL);
CREATE TABLE CartItems(CartId int NOT NULL REFERENCES Carts(Id), ProductId int NOT NULL REFERENCES Products(Id), Quantity int NOT NULL CHECK(Quantity BETWEEN 1 AND 99), PRIMARY KEY(CartId,ProductId));
CREATE TABLE DeliveryAddresses(Id int IDENTITY PRIMARY KEY, UserId int NOT NULL REFERENCES Users(Id), Address nvarchar(400) NOT NULL, Latitude decimal(9,6) NULL, Longitude decimal(9,6) NULL, CHECK((Latitude IS NULL AND Longitude IS NULL) OR (Latitude IS NOT NULL AND Longitude IS NOT NULL AND Latitude BETWEEN -90 AND 90 AND Longitude BETWEEN -180 AND 180)));
CREATE TABLE Coupons(Id int IDENTITY PRIMARY KEY, Code nvarchar(30) UNIQUE NOT NULL, Kind varchar(12) NOT NULL CHECK(Kind IN ('Percent','Fixed')), Value decimal(12,2) NOT NULL CHECK(Value>0), Minimum decimal(12,2) NOT NULL CHECK(Minimum>=0), ExpiresAt datetime2 NOT NULL, UsageLimit int NOT NULL CHECK(UsageLimit>0), Active bit NOT NULL, CHECK(Kind<>'Percent' OR Value<=100));
CREATE TABLE Orders(Id int IDENTITY PRIMARY KEY, UserId int NOT NULL REFERENCES Users(Id), RequestId uniqueidentifier NOT NULL, CustomerName nvarchar(100) NOT NULL, Email nvarchar(320) NOT NULL, Phone nvarchar(30) NOT NULL, Fulfillment varchar(15) NOT NULL CHECK(Fulfillment IN ('Dine-in','Takeaway','Delivery')), AddressId int NULL REFERENCES DeliveryAddresses(Id), Instructions nvarchar(500) NOT NULL, Status varchar(20) NOT NULL DEFAULT 'Pending' CHECK(Status IN ('Pending','Accepted','Preparing','Ready','Out for Delivery','Delivered','Cancelled')), Subtotal decimal(16,2) NOT NULL, Tax decimal(16,2) NOT NULL, Discount decimal(16,2) NOT NULL, Total decimal(16,2) NOT NULL CHECK(Total>=0), CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), UNIQUE(UserId, RequestId));
CREATE INDEX IX_Orders_UserDate ON Orders(UserId,CreatedAt DESC);
CREATE INDEX IX_Orders_StatusDate ON Orders(Status,CreatedAt DESC);
CREATE TABLE OrderItems(OrderId int NOT NULL REFERENCES Orders(Id), ProductId int NOT NULL REFERENCES Products(Id), Name nvarchar(120) NOT NULL, UnitPrice decimal(12,2) NOT NULL CHECK(UnitPrice>=0), Quantity int NOT NULL CHECK(Quantity>0), PRIMARY KEY(OrderId,ProductId));
CREATE TABLE OrderStatusHistory(Id int IDENTITY PRIMARY KEY, OrderId int NOT NULL REFERENCES Orders(Id), Status varchar(20) NOT NULL, ChangedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE INDEX IX_History_Order ON OrderStatusHistory(OrderId,Id);
CREATE TABLE Payments(OrderId int PRIMARY KEY REFERENCES Orders(Id), Method varchar(12) NOT NULL CHECK(Method IN ('Cash','Stripe')), Status varchar(12) NOT NULL DEFAULT 'Pending' CHECK(Status IN ('Pending','Paid','Failed','Cancelled')), SessionId nvarchar(200) NULL, IntentId nvarchar(200) NULL, Amount decimal(16,2) NOT NULL, UpdatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE UNIQUE INDEX UX_Payment_Session ON Payments(SessionId) WHERE SessionId IS NOT NULL;
CREATE INDEX IX_Payments_StatusDate ON Payments(Status,UpdatedAt);
CREATE TABLE Invoices(OrderId int PRIMARY KEY REFERENCES Orders(Id), Number AS ('BB-'+CONVERT(varchar(12),OrderId)) PERSISTED, IssuedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE TABLE CouponUsage(OrderId int PRIMARY KEY REFERENCES Orders(Id), CouponId int NOT NULL REFERENCES Coupons(Id), UsedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE INDEX IX_CouponUsage_Coupon ON CouponUsage(CouponId);
CREATE TABLE Reviews(Id int IDENTITY PRIMARY KEY, OrderId int NOT NULL, ProductId int NOT NULL, Stars int NOT NULL CHECK(Stars BETWEEN 1 AND 5), Comment nvarchar(500) NOT NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), UNIQUE(OrderId,ProductId), FOREIGN KEY(OrderId,ProductId) REFERENCES OrderItems(OrderId,ProductId));
CREATE TABLE Notifications(Id int IDENTITY PRIMARY KEY, UserId int NOT NULL REFERENCES Users(Id), OrderId int NOT NULL REFERENCES Orders(Id), Message nvarchar(300) NOT NULL, IsRead bit NOT NULL DEFAULT 0, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE INDEX IX_Notifications_User ON Notifications(UserId,Id DESC);
CREATE TABLE ActivityLogs(Id bigint IDENTITY PRIMARY KEY, UserId int NOT NULL REFERENCES Users(Id), Action nvarchar(300) NOT NULL, CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
CREATE TABLE CafeSettings(Id int PRIMARY KEY CHECK(Id=1), Name nvarchar(100) NOT NULL, Address nvarchar(300) NOT NULL, Email nvarchar(320) NOT NULL, Phone nvarchar(30) NOT NULL, TaxRate decimal(5,2) NOT NULL CHECK(TaxRate BETWEEN 0 AND 100), LowStock int NOT NULL CHECK(LowStock>=0), Offer nvarchar(220) NOT NULL);
CREATE TABLE StripeEvents(Id nvarchar(200) PRIMARY KEY, ReceivedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME());
END;
COMMIT;
GO
CREATE OR ALTER PROCEDURE dbo.ProvisionRole @FirebaseUid nvarchar(128), @Role varchar(20)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRAN;

    DECLARE @RoleId tinyint = (SELECT Id FROM dbo.Roles WHERE Name=@Role AND Name IN ('Admin','Staff','Customer'));
    IF @RoleId IS NULL
        THROW 51000, 'Choose an existing Admin, Staff, or Customer role.', 1;

    DECLARE @UserId int = (SELECT Id FROM dbo.Users WITH (UPDLOCK,HOLDLOCK) WHERE FirebaseUid=@FirebaseUid);
    IF @UserId IS NULL
        THROW 51001, 'The Firebase account needs an application profile before provisioning.', 1;

    DELETE FROM dbo.UserRoles WHERE UserId=@UserId;
    INSERT dbo.UserRoles (UserId,RoleId) VALUES (@UserId,@RoleId);
    COMMIT;
END;
GO
IF COL_LENGTH('dbo.ProductImages','Content') IS NULL
    ALTER TABLE dbo.ProductImages ADD Content varbinary(max) NULL, MediaType varchar(20) NULL;
GO
IF COL_LENGTH('dbo.Products','Version') IS NULL
    ALTER TABLE dbo.Products ADD Version rowversion NOT NULL;
GO
