CREATE TABLE IF NOT EXISTS `__EFMigrationsHistory` (
    `MigrationId` varchar(150) NOT NULL,
    `ProductVersion` varchar(32) NOT NULL,
    PRIMARY KEY (`MigrationId`)
);

START TRANSACTION;
CREATE TABLE `ApprovalRuleGroups` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` varchar(100) NOT NULL,
    `MinAmount` decimal(18,2) NOT NULL,
    `MaxAmount` decimal(18,2) NULL,
    `Priority` int NOT NULL,
    `IsEnabled` tinyint(1) NOT NULL,
    PRIMARY KEY (`Id`)
);

CREATE TABLE `Departments` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` varchar(50) NOT NULL,
    `Code` varchar(20) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`)
);

CREATE TABLE `ExpenseCategories` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Code` varchar(20) NOT NULL,
    `Name` varchar(50) NOT NULL,
    `DefaultTaxRate` decimal(5,4) NOT NULL,
    `IsEnabled` tinyint(1) NOT NULL,
    `SortOrder` int NOT NULL,
    PRIMARY KEY (`Id`)
);

CREATE TABLE `ApprovalRuleSteps` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `RuleGroupId` int NOT NULL,
    `StepNo` int NOT NULL,
    `ApproverRole` varchar(30) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ApprovalRuleSteps_ApprovalRuleGroups_RuleGroupId` FOREIGN KEY (`RuleGroupId`) REFERENCES `ApprovalRuleGroups` (`Id`) ON DELETE CASCADE
);

CREATE TABLE `DepartmentBudgets` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `DepartmentId` int NOT NULL,
    `BudgetMonth` varchar(7) NOT NULL,
    `BudgetAmount` decimal(18,2) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_DepartmentBudgets_Departments_DepartmentId` FOREIGN KEY (`DepartmentId`) REFERENCES `Departments` (`Id`) ON DELETE RESTRICT
);

CREATE TABLE `Users` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Username` varchar(50) NOT NULL,
    `PasswordHash` varchar(256) NOT NULL,
    `TokenVersion` int NOT NULL DEFAULT 0,
    `RealName` varchar(50) NOT NULL,
    `Role` varchar(30) NOT NULL,
    `DepartmentId` int NOT NULL,
    `IsActive` tinyint(1) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_Users_Departments_DepartmentId` FOREIGN KEY (`DepartmentId`) REFERENCES `Departments` (`Id`) ON DELETE RESTRICT
);

CREATE TABLE `ExpenseClaims` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `ClaimNo` varchar(32) NOT NULL,
    `Title` varchar(100) NOT NULL,
    `UserId` int NOT NULL,
    `DepartmentId` int NOT NULL,
    `CategoryId` int NOT NULL,
    `TotalAmount` decimal(18,2) NOT NULL,
    `TotalTaxAmount` decimal(18,2) NOT NULL,
    `Status` varchar(30) NOT NULL,
    `CurrentStep` int NOT NULL,
    `CurrentRound` int NOT NULL,
    `Remark` varchar(500) NULL,
    `SubmittedAt` datetime(6) NULL,
    `CompletedAt` datetime(6) NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `UpdatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ExpenseClaims_Departments_DepartmentId` FOREIGN KEY (`DepartmentId`) REFERENCES `Departments` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_ExpenseClaims_ExpenseCategories_CategoryId` FOREIGN KEY (`CategoryId`) REFERENCES `ExpenseCategories` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_ExpenseClaims_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE TABLE `Notifications` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `UserId` int NOT NULL,
    `Title` varchar(100) NOT NULL,
    `Content` varchar(500) NOT NULL,
    `RelatedClaimId` int NULL,
    `IsRead` tinyint(1) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_Notifications_Users_UserId` FOREIGN KEY (`UserId`) REFERENCES `Users` (`Id`) ON DELETE CASCADE
);

CREATE TABLE `ApprovalRecords` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `ClaimId` int NOT NULL,
    `Round` int NOT NULL,
    `StepNo` int NOT NULL,
    `ApproverId` int NOT NULL,
    `ApproverRole` varchar(30) NOT NULL,
    `Action` varchar(20) NOT NULL,
    `Comment` varchar(500) NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ApprovalRecords_ExpenseClaims_ClaimId` FOREIGN KEY (`ClaimId`) REFERENCES `ExpenseClaims` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_ApprovalRecords_Users_ApproverId` FOREIGN KEY (`ApproverId`) REFERENCES `Users` (`Id`) ON DELETE RESTRICT
);

CREATE TABLE `Attachments` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `ClaimId` int NOT NULL,
    `OriginalFileName` varchar(255) NOT NULL,
    `FilePath` varchar(500) NOT NULL,
    `ContentType` varchar(100) NOT NULL,
    `FileSize` bigint NOT NULL,
    `UploadedBy` int NOT NULL,
    `UploadedAt` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_Attachments_ExpenseClaims_ClaimId` FOREIGN KEY (`ClaimId`) REFERENCES `ExpenseClaims` (`Id`) ON DELETE CASCADE
);

CREATE TABLE `ExpenseItems` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `ClaimId` int NOT NULL,
    `InvoiceNo` varchar(50) NOT NULL,
    `InvoiceDate` datetime(6) NOT NULL,
    `CategoryId` int NOT NULL,
    `Amount` decimal(18,2) NOT NULL,
    `TaxRate` decimal(5,4) NOT NULL,
    `TaxAmount` decimal(18,2) NOT NULL,
    `Description` varchar(200) NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ExpenseItems_ExpenseCategories_CategoryId` FOREIGN KEY (`CategoryId`) REFERENCES `ExpenseCategories` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_ExpenseItems_ExpenseClaims_ClaimId` FOREIGN KEY (`ClaimId`) REFERENCES `ExpenseClaims` (`Id`) ON DELETE CASCADE
);

CREATE INDEX `IX_ApprovalRecords_ApproverId` ON `ApprovalRecords` (`ApproverId`);

CREATE INDEX `IX_ApprovalRecords_ClaimId_Round` ON `ApprovalRecords` (`ClaimId`, `Round`);

CREATE UNIQUE INDEX `IX_ApprovalRuleSteps_RuleGroupId_StepNo` ON `ApprovalRuleSteps` (`RuleGroupId`, `StepNo`);

CREATE INDEX `IX_Attachments_ClaimId` ON `Attachments` (`ClaimId`);

CREATE UNIQUE INDEX `IX_DepartmentBudgets_DepartmentId_BudgetMonth` ON `DepartmentBudgets` (`DepartmentId`, `BudgetMonth`);

CREATE UNIQUE INDEX `IX_Departments_Code` ON `Departments` (`Code`);

CREATE UNIQUE INDEX `IX_ExpenseCategories_Code` ON `ExpenseCategories` (`Code`);

CREATE INDEX `IX_ExpenseClaims_CategoryId` ON `ExpenseClaims` (`CategoryId`);

CREATE UNIQUE INDEX `IX_ExpenseClaims_ClaimNo` ON `ExpenseClaims` (`ClaimNo`);

CREATE INDEX `IX_ExpenseClaims_DepartmentId_Status` ON `ExpenseClaims` (`DepartmentId`, `Status`);

CREATE INDEX `IX_ExpenseClaims_UserId` ON `ExpenseClaims` (`UserId`);

CREATE INDEX `IX_ExpenseItems_CategoryId` ON `ExpenseItems` (`CategoryId`);

CREATE INDEX `IX_ExpenseItems_ClaimId` ON `ExpenseItems` (`ClaimId`);

CREATE INDEX `IX_ExpenseItems_InvoiceNo` ON `ExpenseItems` (`InvoiceNo`);

CREATE INDEX `IX_Notifications_UserId` ON `Notifications` (`UserId`);

CREATE INDEX `IX_Users_DepartmentId` ON `Users` (`DepartmentId`);

CREATE UNIQUE INDEX `IX_Users_Username` ON `Users` (`Username`);

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261223124526_InitialCreate', '10.0.12');

ALTER TABLE `ExpenseClaims` ADD `BudgetMonth` varchar(7) NULL;

ALTER TABLE `ExpenseClaims` ADD `CurrentApproverRole` varchar(30) NULL;

ALTER TABLE `ExpenseClaims` ADD `RuleGroupId` int NULL;

ALTER TABLE `ExpenseClaims` ADD `Version` int NOT NULL DEFAULT 0;

CREATE TABLE `ClaimApprovalSteps` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `ClaimId` int NOT NULL,
    `Round` int NOT NULL,
    `StepNo` int NOT NULL,
    `ApproverRole` varchar(30) NOT NULL,
    `NodeStatus` varchar(20) NOT NULL,
    `ActedBy` int NULL,
    `ActedAt` datetime(6) NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_ClaimApprovalSteps_ExpenseClaims_ClaimId` FOREIGN KEY (`ClaimId`) REFERENCES `ExpenseClaims` (`Id`) ON DELETE CASCADE
);

CREATE INDEX `IX_ExpenseClaims_DepartmentId_BudgetMonth_Status` ON `ExpenseClaims` (`DepartmentId`, `BudgetMonth`, `Status`);

CREATE INDEX `IX_ExpenseClaims_Status_CurrentApproverRole` ON `ExpenseClaims` (`Status`, `CurrentApproverRole`);

CREATE UNIQUE INDEX `IX_ApprovalRecords_ClaimId_Round_StepNo` ON `ApprovalRecords` (`ClaimId`, `Round`, `StepNo`);

CREATE UNIQUE INDEX `IX_ClaimApprovalSteps_ClaimId_Round_StepNo` ON `ClaimApprovalSteps` (`ClaimId`, `Round`, `StepNo`);

DROP INDEX IX_ApprovalRecords_ClaimId_Round ON ApprovalRecords;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261224052130_HardenWorkflowFoundation', '10.0.12');

ALTER TABLE `Users` ADD `TokenVersion` int NOT NULL DEFAULT 0;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261231030319_AddUserTokenVersion', '10.0.12');

COMMIT;

