-- Schema of a dev database built through Django's full migration history (0001..0018, pg_dump --schema-only).
-- Names differ from the model-derived schema (e.g. responses_questionnaireresponse_pkey); adoption must handle both.
CREATE TABLE public.auth_user (id serial PRIMARY KEY);
-- Stubs for the other Django tables the dev database had; DropDjangoLeftovers removes them.
CREATE TABLE public.django_content_type (id serial PRIMARY KEY);
CREATE TABLE public.django_admin_log (id serial PRIMARY KEY, user_id integer REFERENCES public.auth_user(id),
    content_type_id integer REFERENCES public.django_content_type(id));
CREATE TABLE public.django_migrations (id serial PRIMARY KEY);
CREATE TABLE public.django_session (session_key varchar(40) PRIMARY KEY);
CREATE TABLE public.auth_group (id serial PRIMARY KEY);
CREATE TABLE public.auth_permission (id serial PRIMARY KEY);
CREATE TABLE public.auth_group_permissions (id serial PRIMARY KEY);
CREATE TABLE public.auth_user_groups (id serial PRIMARY KEY);
CREATE TABLE public.auth_user_user_permissions (id serial PRIMARY KEY);
CREATE TABLE public.questionnaires_battery (
    id uuid NOT NULL,
    name character varying(255) NOT NULL,
    share_token uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    battery_type_id uuid NOT NULL
);
CREATE TABLE public.questionnaires_batterytype (
    id uuid NOT NULL,
    title character varying(255) NOT NULL,
    description text,
    questionnaire_type_ids jsonb NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    owner_id integer
);
CREATE TABLE public.questionnaires_questionnaire (
    id uuid NOT NULL,
    answers_json jsonb NOT NULL,
    submitted_at timestamp with time zone,
    questionnaire_type_id uuid NOT NULL,
    name character varying(255) NOT NULL,
    share_token uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    questionnaire_json_snapshot jsonb NOT NULL,
    metrics_json jsonb NOT NULL,
    battery_order integer,
    battery_id uuid,
    CONSTRAINT questionnaires_questionnaire_battery_order_check CHECK ((battery_order >= 0))
);
CREATE TABLE public.questionnaires_questionnairetype (
    id uuid NOT NULL,
    title character varying(255) NOT NULL,
    questionnaire_json jsonb NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    owner_id integer
);
ALTER TABLE ONLY public.questionnaires_battery
    ADD CONSTRAINT questionnaires_battery_pkey PRIMARY KEY (id);
ALTER TABLE ONLY public.questionnaires_battery
    ADD CONSTRAINT questionnaires_battery_share_token_key UNIQUE (share_token);
ALTER TABLE ONLY public.questionnaires_batterytype
    ADD CONSTRAINT questionnaires_batterytype_pkey PRIMARY KEY (id);
ALTER TABLE ONLY public.questionnaires_questionnairetype
    ADD CONSTRAINT questionnaires_questionnaire_pkey PRIMARY KEY (id);
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT questionnaires_questionnaire_share_token_fd061900_uniq UNIQUE (share_token);
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT responses_questionnaireresponse_pkey PRIMARY KEY (id);
CREATE INDEX questionnaires_battery_battery_type_id_8895d766 ON public.questionnaires_battery USING btree (battery_type_id);
CREATE INDEX questionnaires_batterytype_owner_id_37d17dd4 ON public.questionnaires_batterytype USING btree (owner_id);
CREATE INDEX questionnaires_questionnaire_battery_id_fb04baeb ON public.questionnaires_questionnaire USING btree (battery_id);
CREATE INDEX questionnaires_questionnaire_owner_id_3737fcbb ON public.questionnaires_questionnairetype USING btree (owner_id);
CREATE INDEX questionnaires_questionnaire_share_token_fd061900 ON public.questionnaires_questionnaire USING btree (share_token);
CREATE INDEX responses_questionnaireresponse_questionnaire_id_4d60a424 ON public.questionnaires_questionnaire USING btree (questionnaire_type_id);
ALTER TABLE ONLY public.questionnaires_battery
    ADD CONSTRAINT questionnaires_batte_battery_type_id_8895d766_fk_questionn FOREIGN KEY (battery_type_id) REFERENCES public.questionnaires_batterytype(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_batterytype
    ADD CONSTRAINT questionnaires_batterytype_owner_id_37d17dd4_fk_auth_user_id FOREIGN KEY (owner_id) REFERENCES public.auth_user(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT questionnaires_quest_battery_id_fb04baeb_fk_questionn FOREIGN KEY (battery_id) REFERENCES public.questionnaires_battery(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT questionnaires_quest_questionnaire_type_i_80fcedae_fk_questionn FOREIGN KEY (questionnaire_type_id) REFERENCES public.questionnaires_questionnairetype(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_questionnairetype
    ADD CONSTRAINT questionnaires_questionnaire_owner_id_3737fcbb_fk_auth_user_id FOREIGN KEY (owner_id) REFERENCES public.auth_user(id) DEFERRABLE INITIALLY DEFERRED;
