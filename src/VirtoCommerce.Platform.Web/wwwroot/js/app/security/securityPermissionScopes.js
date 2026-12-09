// Scope pickers for the platform permission platform:security:update:role:
// RoleScope - only these roles (by name) may be assigned or removed;
// AccountTypeScope - only for users of these account types.
angular.module('platformWebApp')
    .run(['$q', 'platformWebApp.bladeNavigationService', 'platformWebApp.permissionScopeResolver', 'platformWebApp.roles', 'platformWebApp.accountOptions',
        function ($q, bladeNavigationService, permissionScopeResolver, roles, accountOptions) {
            var pickerTemplate = '$(Platform)/Scripts/app/security/blades/common/scope-value-pick-from-simple-list.tpl.html';
            var pickerController = 'platformWebApp.security.scopeValuePickFromSimpleListController';

            // The list picker asks for criteria.objectIds when it shows what is already selected
            function selectedItems(criteria) {
                return _.map(criteria.objectIds, function (x) { return { id: x, name: x }; });
            }

            function toResource(promise) {
                return { $promise: promise };
            }

            function showPicker(scope, subtitle, dataService, blade, callback) {
                bladeNavigationService.showBlade({
                    id: 'scope-value-pick',
                    title: scope.title,
                    subtitle: subtitle,
                    currentEntity: scope,
                    onChangesConfirmedFn: callback,
                    dataService: dataService,
                    controller: pickerController,
                    template: pickerTemplate
                }, blade);
            }

            // The scope value is the role name: the platform keeps user roles by name
            var roleDataService = {
                search: function (criteria) {
                    if (criteria.objectIds) {
                        var items = selectedItems(criteria);
                        return toResource($q.resolve({ results: items, totalCount: items.length }));
                    }

                    var request = { keyword: criteria.searchPhrase, skip: criteria.skip, take: criteria.take };
                    return toResource(roles.search(request).$promise.then(function (data) {
                        return {
                            results: _.map(data.results, function (x) { return { id: x.name, name: x.name }; }),
                            totalCount: data.totalCount
                        };
                    }));
                }
            };

            // The account types of the platform (the list can be extended); the built-in ones when they can't be read
            var builtInAccountTypes = ['Customer', 'Manager', 'Administrator'];
            function loadAccountTypes() {
                return accountOptions.load().then(function (options) {
                    return options && options.accountTypes && options.accountTypes.length
                        ? _.map(options.accountTypes, function (x) { return { id: x.key, name: x.value || x.key }; })
                        : _.map(builtInAccountTypes, function (x) { return { id: x, name: x }; });
                });
            }

            var accountTypeDataService = {
                search: function (criteria) {
                    if (criteria.objectIds) {
                        return toResource($q.resolve({ results: selectedItems(criteria), totalCount: criteria.objectIds.length }));
                    }
                    return toResource(loadAccountTypes().then(function (types) {
                        var phrase = (criteria.searchPhrase || '').toLowerCase();
                        var items = criteria.skip ? [] : _.filter(types, function (x) {
                            return !phrase || x.id.toLowerCase().indexOf(phrase) >= 0 || x.name.toLowerCase().indexOf(phrase) >= 0;
                        });
                        return { results: items, totalCount: items.length };
                    }));
                }
            };

            permissionScopeResolver.register({
                type: 'RoleScope',
                title: 'platform.permission-scopes.role-scope.title',
                selectFn: function (blade, callback) {
                    showPicker(this, 'platform.permission-scopes.role-scope.subtitle', roleDataService, blade, callback);
                }
            });

            permissionScopeResolver.register({
                type: 'AccountTypeScope',
                title: 'platform.permission-scopes.account-type-scope.title',
                selectFn: function (blade, callback) {
                    showPicker(this, 'platform.permission-scopes.account-type-scope.subtitle', accountTypeDataService, blade, callback);
                }
            });
        }]);
