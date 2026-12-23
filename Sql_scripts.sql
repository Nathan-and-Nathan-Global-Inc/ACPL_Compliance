
--review changes 19-12-2026
alter table certi_comp_tracker add agency_slno int not null default 0;
ALTER TABLE [dbo].[certi_comp_tracker]  WITH CHECK ADD  CONSTRAINT [FK_certi_comp_tracker_agency_master] FOREIGN KEY([agency_slno])
REFERENCES [dbo].[agency_master] ([id])
GO

ALTER TABLE [dbo].[certi_comp_tracker] CHECK CONSTRAINT [FK_certi_comp_tracker_agency_master]
GO


alter table legal_act_child add dept_slno int ;

alter table factory_act_child add dept_slno int ;

alter table legal_act_child alter column responsibility varchar(100);

alter table factory_act_child alter column responsibility varchar(100);

alter table legal_act_master add is_renewal_appl bit not null default 1;

alter table factory_act_master add is_renewal_appl bit not null default 1;

alter table factory_act_child add file_upload varchar(300);

USE [acpl_compliance]
GO

/****** Object:  Table [dbo].[agency_master]    Script Date: 19-12-2026 15:28:01 ******/
SET ANSI_NULLS ON
GO

SET QUOTED_IDENTIFIER ON
GO

SET ANSI_PADDING ON
GO

CREATE TABLE [dbo].[agency_master](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[agency_desc] [varchar](300) NOT NULL,
	[del_status] [bit] NOT NULL DEFAULT ((0)),
 CONSTRAINT [pk_agency] PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
) ON [PRIMARY]

GO

SET ANSI_PADDING OFF
GO

--legal act transaction change 29-12-2026

ALTER TABLE legal_act_hdr ADD is_not_applicable BIT NOT NULL DEFAULT 0;

 