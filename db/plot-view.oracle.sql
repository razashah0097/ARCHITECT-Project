-- RUN THIS ON ORACLE. It does not work on SQL Server.
-- TEMPLATE for the organisation's Oracle database.
-- The version with the real table and column names is not kept here while this repository is public.
-- Keep the names after AS exactly as they are: the portal reads them. Change the names before AS to the real
-- MEM_PLOT columns, and add joins if the customer or project details are in other tables.
CREATE OR REPLACE VIEW VW_ARCH_PLOT_INFO AS
SELECT TO_CHAR(PLOT_ID) AS PLOT_REF,        -- unique and never reused
       PROJECT_ID       AS PROJECT_ID,
       PROJECT_NAME     AS PROJECT_NAME,
       PLOT_NO          AS PLOT_NO,
       BLOCK            AS BLOCK,
       PLOT_SIZE        AS PLOT_SIZE,       -- must be written as in ARCH_FEE_PLAN, for example "5 Marla"
       AREA_SQFT        AS PLOT_AREA_SQFT,  -- a number, in square feet
       CATEGORY         AS PLOT_CATEGORY,
       MEMBER_NAME      AS CUSTOMER_NAME,
       CNIC             AS CNIC,
       MOBILE_NO        AS CONTACT_NO       -- sign-in codes are sent here
FROM MEM_PLOT;

-- Give the portal its own login that can read this view and nothing else:
-- CREATE USER ARCH_PORTAL_RO IDENTIFIED BY "<password>";
-- GRANT CREATE SESSION TO ARCH_PORTAL_RO;
-- GRANT SELECT ON VW_ARCH_PLOT_INFO TO ARCH_PORTAL_RO;
